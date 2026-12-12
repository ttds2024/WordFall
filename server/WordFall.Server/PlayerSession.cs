using System.Net.WebSockets;
using System.Text;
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

    private readonly Channel<string> outbox = Channel.CreateBounded<string>(
        new BoundedChannelOptions(MaxQueued) { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite });

    public string Name { get; set; } = "";
    public string? Avatar { get; set; }
    public string PlayerId { get; private set; } = "";
    public string Provider { get; private set; } = "";

    public void Send(ServerMessage message)
    {
        if (!outbox.Writer.TryWrite(Json.Write(message)))
            logger.LogWarning("Dropped a message to a player who is not reading");
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        var writer = WriteAsync(cancel);
        try
        {
            if (await AuthenticateAsync(cancel))
                await ReadAsync(cancel);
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
            outbox.Writer.TryComplete();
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

    private async Task<bool> AuthenticateAsync(CancellationToken cancel)
    {
        var message = await ReceiveMessageAsync(cancel);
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

    private async Task ReadAsync(CancellationToken cancel)
    {
        while (socket.State == WebSocketState.Open)
        {
            var message = await ReceiveMessageAsync(cancel);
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

    private async Task<ClientMessage?> ReceiveMessageAsync(CancellationToken cancel)
    {
        var buffer = new byte[MaxMessageBytes];
        var length = 0;
        ValueWebSocketReceiveResult result;
        do
        {
            if (length == buffer.Length)
            {
                await socket.CloseAsync(WebSocketCloseStatus.MessageTooBig, null, cancel);
                return null;
            }

            result = await socket.ReceiveAsync(buffer.AsMemory(length), cancel);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            if (result.MessageType != WebSocketMessageType.Text) return null;
            length += result.Count;
        } while (!result.EndOfMessage);

        return Json.Read(Encoding.UTF8.GetString(buffer, 0, length));
    }

    private async Task WriteAsync(CancellationToken cancel)
    {
        try
        {
            await foreach (var text in outbox.Reader.ReadAllAsync(cancel))
            {
                if (socket.State != WebSocketState.Open) break;
                await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, cancel);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The player went away; the reader notices too.
        }
    }
}
