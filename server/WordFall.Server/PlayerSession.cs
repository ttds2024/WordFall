using System.Buffers;
using System.Diagnostics.Metrics;
using System.Net.WebSockets;
using System.Threading.Channels;
using WordFall.Server.Auth;

namespace WordFall.Server;

/// <summary>
/// A WebSocket connection is admitted to the lobby only after its first frame proves
/// a valid provider-scoped access JWT. Player identity is never read from game messages.
/// </summary>
public sealed class PlayerSession(
    WebSocket socket, Lobby lobby, PlayerTokenService tokens, ILogger logger) : IPlayer
{
    public const int MaxMessageBytes = 4096;
    private const int MaxQueued = 256;
    private static readonly TimeSpan AuthenticationTimeout = TimeSpan.FromSeconds(5);
    private static readonly Meter OutboxMeter = new("WordFall.Server.WebSockets");
    private static readonly Counter<long> ClosedOutboxSends =
        OutboxMeter.CreateCounter<long>("wordfall.websocket.outbox.closed");
    private static readonly Counter<long> FullOutboxSends =
        OutboxMeter.CreateCounter<long>("wordfall.websocket.outbox.full");

    private readonly Channel<byte[]> outbox = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(MaxQueued) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly System.Threading.Lock outboxGate = new();
    private bool outboxCompleted;
    private bool outboxOverflowed;

    public string Name { get; set; } = "";
    public string? Avatar { get; set; }
    public string PlayerId { get; private set; } = "";
    public string Provider { get; private set; } = "";

    public void Send(ServerMessage message)
    {
        var overflowed = false;
        lock (outboxGate)
        {
            // Completion and writes share this gate, so a failed TryWrite on a completed
            // channel cannot be mistaken for backpressure.
            if (outboxCompleted)
            {
                ClosedOutboxSends.Add(1);
                logger.LogDebug("Ignoring outbound WebSocket message because the session outbox is closed");
                return;
            }

            // A full queue is handled once per session; later sends must not spam logs
            // or repeatedly abort the same socket.
            if (outboxOverflowed) return;
            if (outbox.Writer.TryWrite(Json.WriteUtf8(message))) return;

            outboxOverflowed = true;
            overflowed = true;
        }

        if (!overflowed) return;
        FullOutboxSends.Add(1);
        logger.LogWarning("Closing a slow WebSocket player because its outbound queue is full");
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            socket.Abort();
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        var writer = WriteAsync(cancel);
        var buffer = ArrayPool<byte>.Shared.Rent(MaxMessageBytes);
        try
        {
            if (await AuthenticateAsync(buffer, cancel))
                await ReadAsync(buffer, cancel);
            else if (socket.State == WebSocketState.Open)
                await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Authentication required", cancel);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The player went away.
        }
        finally
        {
            if (!string.IsNullOrEmpty(PlayerId)) lobby.Disconnected(this);
            lock (outboxGate)
            {
                outboxCompleted = true;
                outbox.Writer.TryComplete();
            }
            ArrayPool<byte>.Shared.Return(buffer);
        }
        await writer;
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            }
            catch (WebSocketException)
            {
                // Already gone.
            }
        }
    }

    private async Task<bool> AuthenticateAsync(byte[] buffer, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(AuthenticationTimeout);

        ClientMessage? message;
        try
        {
            message = await ReceiveMessageAsync(buffer, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return false;
        }

        if (message is null || message.Type != "auth" ||
            !tokens.TryValidate(message.AccessToken, out var principal) ||
            !tokens.TryReadIdentity(principal, out var provider, out var playerId, out var name))
        {
            Send(new ErrorMessage("unauthorized"));
            return false;
        }

        Provider = provider;
        PlayerId = playerId;
        Name = Lobby.CleanName(name);
        return true;
    }

    private async Task ReadAsync(byte[] buffer, CancellationToken cancel)
    {
        while (socket.State == WebSocketState.Open)
        {
            var message = await ReceiveMessageAsync(buffer, cancel);
            if (message is null)
            {
                Send(new ErrorMessage("badRequest"));
                continue;
            }

            if (message.Type == "auth")
            {
                Send(new ErrorMessage("badRequest"));
                continue;
            }

            lobby.Handle(this, message);
        }
    }

    private async Task<ClientMessage?> ReceiveMessageAsync(byte[] buffer, CancellationToken cancel)
    {
        var length = 0;
        ValueWebSocketReceiveResult result;
        do
        {
            if (length == MaxMessageBytes)
            {
                await socket.CloseAsync(WebSocketCloseStatus.MessageTooBig, null, cancel);
                return null;
            }

            result = await socket.ReceiveAsync(buffer.AsMemory(length, MaxMessageBytes - length), cancel);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            if (result.MessageType != WebSocketMessageType.Text) return null;
            length += result.Count;
        } while (!result.EndOfMessage);

        return Json.Read(buffer.AsSpan(0, length));
    }

    private async Task WriteAsync(CancellationToken cancel)
    {
        try
        {
            await foreach (var payload in outbox.Reader.ReadAllAsync(cancel))
            {
                if (socket.State != WebSocketState.Open) break;
                await socket.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, true, cancel);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The player went away; the reader notices too.
        }
    }
}
