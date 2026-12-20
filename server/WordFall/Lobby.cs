using System.Collections.Concurrent;
using System.Security.Cryptography;
using WordFall.Server.Persistence;

namespace WordFall.Server;

/// <summary>
/// Provider-isolated matchmaking: each provider has independent queues and private rooms.
/// </summary>
public sealed class Lobby(
    Dictionaries dictionaries,
    ILogger<Lobby> logger,
    IProviderRatingRepository ratings,
    uint? fixedSeed = null)
{
    private const string CodeLetters = "ABCDEFGHJKMNPQRSTUVWXYZ";
    public const int MaxNameLength = 24;

    private readonly System.Threading.Lock gate = new();
    private readonly Dictionary<(string Provider, string Lang), IPlayer> queue = [];
    private readonly Dictionary<IPlayer, (string Provider, string Lang)> queuedByPlayer = [];
    private readonly Dictionary<string, (IPlayer Host, string Lang, string Provider)> rooms = [];
    private readonly Dictionary<IPlayer, string> roomCodeByHost = [];
    private readonly ConcurrentDictionary<IPlayer, Match> matches = new();
    private int activeMatchCount;

    public int MatchCount => Volatile.Read(ref activeMatchCount);

    public static string CleanName(string? name)
    {
        var clean = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > MaxNameLength ? clean[..MaxNameLength] : clean;
    }

    public void Handle(IPlayer player, ClientMessage message)
    {
        if (message.Type is "quick" or "create" or "join")
            player.Avatar = string.Equals(player.Provider, "vk", StringComparison.Ordinal)
                ? CleanVkAvatar(message.Avatar)
                : null;
        if (matches.TryGetValue(player, out var match))
        {
            match.Handle(player, message);
            return;
        }

        switch (message.Type)
        {
            case "quick": Quick(player, message); break;
            case "create": Create(player, message); break;
            case "join": Join(player, message); break;
            case "leave": Disconnected(player); break;
        }
    }

    private static string? CleanVkAvatar(string? avatar)
    {
        if (string.IsNullOrWhiteSpace(avatar) || avatar.Length > 2048 ||
            !Uri.TryCreate(avatar, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return null;
        var host = uri.Host;
        var allowed = host.EndsWith(".userapi.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".vkuserphoto.ru", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("vk.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".vk.com", StringComparison.OrdinalIgnoreCase);
        return allowed ? uri.ToString() : null;
    }

    private bool CheckLanguage(IPlayer player, string? lang)
    {
        if (Tiles.IsLanguage(lang) && dictionaries.For(lang!) is not null) return true;
        player.Send(new ErrorMessage("badRequest"));
        return false;
    }

    private void Quick(IPlayer player, ClientMessage message)
    {
        if (!CheckLanguage(player, message.Lang)) return;
        var key = (player.Provider, message.Lang!);
        IPlayer? opponent;
        lock (gate)
        {
            Forget(player);
            if (!queue.Remove(key, out opponent))
            {
                queue[key] = player;
                queuedByPlayer[player] = key;
                opponent = null;
            }
            else
            {
                queuedByPlayer.Remove(opponent);
                if (string.Equals(opponent.PlayerId, player.PlayerId, StringComparison.Ordinal))
                {
                    // A second browser/session for the same account is not a valid opponent.
                    // Keep the newest search active instead of ending matchmaking with an error.
                    queue[key] = player;
                    queuedByPlayer[player] = key;
                    opponent = null;
                }
            }
        }
        if (opponent is null) player.Send(new WaitingMessage());
        else StartMatch(opponent, player, message.Lang!);
    }

    private void Create(IPlayer player, ClientMessage message)
    {
        if (!CheckLanguage(player, message.Lang)) return;
        string code;
        lock (gate)
        {
            Forget(player);
            do code = NewCode(); while (rooms.ContainsKey(code));
            rooms[code] = (player, message.Lang!, player.Provider);
            roomCodeByHost[player] = code;
        }
        player.Send(new RoomMessage(code));
    }

    private void Join(IPlayer player, ClientMessage message)
    {
        var code = (message.Code ?? "").Trim().ToUpperInvariant();
        (IPlayer Host, string Lang, string Provider) room;
        lock (gate)
        {
            if (!rooms.TryGetValue(code, out room))
            {
                player.Send(new ErrorMessage("noRoom"));
                return;
            }
            if (string.Equals(room.Host.PlayerId, player.PlayerId, StringComparison.Ordinal))
            {
                player.Send(new ErrorMessage("selfMatch"));
                return;
            }
            if (!string.Equals(player.Provider, room.Provider, StringComparison.Ordinal))
            {
                player.Send(new ErrorMessage("provider"));
                return;
            }
            if (message.Lang is not null && message.Lang != room.Lang)
            {
                player.Send(new ErrorMessage("language"));
                return;
            }
            Forget(player);
            rooms.Remove(code);
            roomCodeByHost.Remove(room.Host);
        }
        StartMatch(room.Host, player, room.Lang);
    }

    private void StartMatch(IPlayer first, IPlayer second, string lang)
    {
        if (!string.Equals(first.Provider, second.Provider, StringComparison.Ordinal))
            throw new InvalidOperationException("Cross-provider matches are forbidden.");
        if (string.Equals(first.PlayerId, second.PlayerId, StringComparison.Ordinal))
            throw new InvalidOperationException("A player cannot match against another session of the same account.");

        var seed = fixedSeed ?? BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
        var state = new MatchState(seed, lang, dictionaries.For(lang)!);
        Match match;
        int count;
        lock (gate)
        {
            match = new Match(first, second, state, first.Provider, ratings, Finished, logger);
            matches[first] = match;
            matches[second] = match;
            count = Interlocked.Increment(ref activeMatchCount);
        }
        logger.LogInformation("Match started ({Provider}/{Lang}); {Count} running", first.Provider, lang, count);
        match.Start();
    }

    private void Finished(Match match)
    {
        foreach (var player in match.Players)
            matches.TryRemove(player, out _);

        // Match invokes this callback exactly once, after either timeout or player leave.
        // Disconnected() may already have removed both player entries, so the counter
        // must not depend on whether TryRemove finds an entry here.
        var count = Interlocked.Decrement(ref activeMatchCount);
        if (count < 0)
            logger.LogCritical("Active match counter became negative after match completion.");
    }

    public void Disconnected(IPlayer player)
    {
        Match? match;
        lock (gate)
        {
            Forget(player);
            matches.TryRemove(player, out match);
        }
        match?.Leave(player);
    }

    private void Forget(IPlayer player)
    {
        if (queuedByPlayer.Remove(player, out var queueKey) &&
            queue.TryGetValue(queueKey, out var waiting) &&
            ReferenceEquals(waiting, player))
            queue.Remove(queueKey);

        if (roomCodeByHost.Remove(player, out var roomCode))
            rooms.Remove(roomCode);
    }

    private static string NewCode() =>
        string.Create(4, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = CodeLetters[RandomNumberGenerator.GetInt32(CodeLetters.Length)];
        });
}
