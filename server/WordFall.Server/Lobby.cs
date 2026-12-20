using System.Collections.Concurrent;
using System.Security.Cryptography;
using WordFall.Server.Persistence;

namespace WordFall.Server;

/// <summary>
/// Provider-isolated matchmaking: each provider has independent queues and private rooms.
/// A provider/player identity may have only one pending lobby presence or active match.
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
    private readonly Dictionary<(string Provider, string PlayerId), IPlayer> pendingByIdentity = [];
    private readonly Dictionary<(string Provider, string PlayerId), Match> activePlayers = [];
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
        Match? match = null;
        var alreadyInMatch = false;

        lock (gate)
        {
            Forget(player);
            if (!TryClaimPending(player))
            {
                alreadyInMatch = true;
            }
            else if (!queue.Remove(key, out var opponent))
            {
                queue[key] = player;
                queuedByPlayer[player] = key;
            }
            else
            {
                // Removing the queue entry also releases the opponent's pending identity.
                Forget(opponent);
                match = CreateMatchLocked(opponent, player, message.Lang!);
            }
        }

        if (alreadyInMatch)
            player.Send(new ErrorMessage("alreadyInMatch"));
        else if (match is null)
            player.Send(new WaitingMessage());
        else
            StartMatch(match, player.Provider, message.Lang!);
    }

    private void Create(IPlayer player, ClientMessage message)
    {
        if (!CheckLanguage(player, message.Lang)) return;
        string? code = null;
        var alreadyInMatch = false;
        lock (gate)
        {
            Forget(player);
            if (!TryClaimPending(player))
            {
                alreadyInMatch = true;
            }
            else
            {
                do code = NewCode(); while (rooms.ContainsKey(code));
                rooms[code] = (player, message.Lang!, player.Provider);
                roomCodeByHost[player] = code;
            }
        }

        if (alreadyInMatch)
            player.Send(new ErrorMessage("alreadyInMatch"));
        else
            player.Send(new RoomMessage(code!));
    }

    private void Join(IPlayer player, ClientMessage message)
    {
        var code = (message.Code ?? "").Trim().ToUpperInvariant();
        Match? match = null;
        string? error = null;
        string? startedLang = null;

        lock (gate)
        {
            if (!rooms.TryGetValue(code, out var room))
            {
                error = "noRoom";
            }
            else if (string.Equals(room.Host.PlayerId, player.PlayerId, StringComparison.Ordinal))
            {
                error = "selfMatch";
            }
            else if (!string.Equals(player.Provider, room.Provider, StringComparison.Ordinal))
            {
                error = "provider";
            }
            else if (message.Lang is not null && message.Lang != room.Lang)
            {
                error = "language";
            }
            else
            {
                Forget(player);
                if (!TryClaimPending(player))
                {
                    error = "alreadyInMatch";
                }
                else
                {
                    rooms.Remove(code);
                    roomCodeByHost.Remove(room.Host);
                    Forget(room.Host);
                    startedLang = room.Lang;
                    match = CreateMatchLocked(room.Host, player, room.Lang);
                }
            }
        }

        if (error is not null)
            player.Send(new ErrorMessage(error));
        else
            StartMatch(match!, player.Provider, startedLang!);
    }

    private void StartMatch(Match match, string provider, string lang)
    {
        logger.LogInformation("Match started ({Provider}/{Lang}); {Count} running", provider, lang, MatchCount);
        match.Start();
    }

    // Must be called while holding gate so queue/room transitions and active reservations
    // are atomic with respect to other sessions belonging to the same account.
    private Match CreateMatchLocked(IPlayer first, IPlayer second, string lang)
    {
        if (!string.Equals(first.Provider, second.Provider, StringComparison.Ordinal))
            throw new InvalidOperationException("Cross-provider matches are forbidden.");
        if (string.Equals(first.PlayerId, second.PlayerId, StringComparison.Ordinal))
            throw new InvalidOperationException("A player cannot match against another session of the same account.");

        var firstIdentity = IdentityOf(first);
        var secondIdentity = IdentityOf(second);
        if (activePlayers.ContainsKey(firstIdentity) || activePlayers.ContainsKey(secondIdentity))
            throw new InvalidOperationException("A player account already has an active match.");

        var seed = fixedSeed ?? BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
        var state = new MatchState(seed, lang, dictionaries.For(lang)!);
        var match = new Match(first, second, state, first.Provider, ratings, Finished, logger);

        pendingByIdentity.Remove(firstIdentity);
        pendingByIdentity.Remove(secondIdentity);
        activePlayers[firstIdentity] = match;
        activePlayers[secondIdentity] = match;
        matches[first] = match;
        matches[second] = match;
        Interlocked.Increment(ref activeMatchCount);
        return match;
    }

    // Must be called while holding gate. A newer session replaces an older queued player
    // or room host, but it cannot take over an identity reserved by an active match.
    private bool TryClaimPending(IPlayer player)
    {
        var identity = IdentityOf(player);
        if (activePlayers.ContainsKey(identity)) return false;

        if (pendingByIdentity.TryGetValue(identity, out var previous) &&
            !ReferenceEquals(previous, player))
            Forget(previous);

        pendingByIdentity[identity] = player;
        return true;
    }

    private void Finished(Match match)
    {
        int count;
        lock (gate)
        {
            foreach (var player in match.Players)
            {
                matches.TryRemove(player, out _);
                var identity = IdentityOf(player);
                if (activePlayers.TryGetValue(identity, out var active) && ReferenceEquals(active, match))
                    activePlayers.Remove(identity);
            }

            // Match invokes this callback exactly once after timeout or player leave.
            // Disconnected() may already have removed both player entries, so the counter
            // must not depend on whether TryRemove finds an entry here.
            count = Interlocked.Decrement(ref activeMatchCount);
        }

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

        var identity = IdentityOf(player);
        if (pendingByIdentity.TryGetValue(identity, out var pending) && ReferenceEquals(pending, player))
            pendingByIdentity.Remove(identity);
    }

    private static (string Provider, string PlayerId) IdentityOf(IPlayer player) =>
        (player.Provider, player.PlayerId);

    private static string NewCode() =>
        string.Create(4, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = CodeLetters[RandomNumberGenerator.GetInt32(CodeLetters.Length)];
        });
}
