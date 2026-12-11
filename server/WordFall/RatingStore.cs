using System.Security.Cryptography;
using System.Text;

namespace WordFall.Server;

public sealed record RatingEntry(
    string PlayerId, string Name, int Rating, int Wins, int Losses, int Draws);

public sealed record RatingUpdate(RatingEntry First, int FirstDelta, RatingEntry Second, int SecondDelta);

public sealed record IdentitySession(string PlayerId, string Name, int Rating, string SessionToken);

/// <summary>Persistent, server-authoritative Elo ratings for guest PvP identities.</summary>
public sealed class RatingStore
{
    public const int InitialRating = 1500;
    private const int KFactor = 32;
    private readonly object gate = new();
    private readonly PostgresStateStore database;
    private RatingStoreState state;

    public RatingStore(PostgresStateStore database, string? legacyPath = null)
    {
        this.database = database;
        state = database.LoadMigrating(
            "ratings-v2",
            "ratings",
            legacyPath,
            () => new RatingStoreState(),
            ResetTestResults,
            deleteOldDocument: true);
    }

    /// <summary>
    /// Links a verified VK account to one persistent WordFall player and issues a random
    /// bearer session. Only the SHA-256 hash of the bearer is persisted.
    /// </summary>
    public IdentitySession CreateVkSession(string vkUserId, string name, string? guestPlayerId = null)
    {
        lock (gate)
        {
            if (!state.VkAccounts.TryGetValue(vkUserId, out var playerId))
            {
                var guestId = Guid.TryParse(guestPlayerId, out var parsedGuestId)
                    ? parsedGuestId.ToString("N")
                    : null;
                playerId = guestId is not null && !state.VkAccounts.Values.Contains(guestId, StringComparer.Ordinal)
                    ? guestId
                    : Guid.NewGuid().ToString("N");
                state.VkAccounts[vkUserId] = playerId;
            }

            var player = GetOrCreate(playerId, name);
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            state.SessionTokens[tokenHash] = playerId;
            Save();
            return new IdentitySession(playerId, player.Name, player.Rating, token);
        }
    }

    /// <summary>Resolves a bearer issued after server-side VK ID verification.</summary>
    public bool TryResolveSessionToken(string? token, out RatingEntry player)
    {
        player = default!;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 256) return false;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        lock (gate)
        {
            if (!state.SessionTokens.TryGetValue(hash, out var playerId) ||
                !state.Players.TryGetValue(playerId, out var existing))
                return false;
            player = existing;
            return true;
        }
    }

    public bool IsLinkedPlayerId(string playerId)
    {
        lock (gate) return state.VkAccounts.Values.Contains(playerId, StringComparer.Ordinal);
    }

    public RatingEntry GetRating(string playerId, string name)
    {
        lock (gate) return GetOrCreate(playerId, name);
    }

    public IReadOnlyList<RatingEntry> GetLeaderboard(string language, int limit = 50)
    {
        lock (gate)
            return OrderLeaderboard(GetLanguagePlayers(language).Values)
                .Take(Math.Clamp(limit, 1, 100))
                .ToArray();
    }

    /// <summary>Global VK-only Elo leaderboard; guests and other providers are excluded.</summary>
    public IReadOnlyList<RatingEntry> GetVkLeaderboard(string language, int limit = 50)
    {
        lock (gate)
        {
            var vkPlayerIds = state.VkAccounts.Values.ToHashSet(StringComparer.Ordinal);
            return OrderLeaderboard(GetLanguagePlayers(language).Values
                    .Where(player => vkPlayerIds.Contains(player.PlayerId)))
                .Take(Math.Clamp(limit, 1, 100))
                .ToArray();
        }
    }

    /// <summary>Returns a VK player's one-based position in the VK-only leaderboard.</summary>
    public (RatingEntry Entry, int Rank)? GetVkLeaderboardPosition(string language, string playerId)
    {
        if (string.IsNullOrWhiteSpace(playerId)) return null;
        lock (gate)
        {
            var vkPlayerIds = state.VkAccounts.Values.ToHashSet(StringComparer.Ordinal);
            if (!vkPlayerIds.Contains(playerId)) return null;
            var ordered = OrderLeaderboard(GetLanguagePlayers(language).Values
                .Where(player => vkPlayerIds.Contains(player.PlayerId))).ToArray();
            var index = Array.FindIndex(ordered, entry =>
                string.Equals(entry.PlayerId, playerId, StringComparison.Ordinal));
            return index < 0 ? null : (ordered[index], index + 1);
        }
    }

    /// <summary>Returns a player's one-based position in the full language leaderboard.</summary>
    public (RatingEntry Entry, int Rank)? GetLeaderboardPosition(string language, string playerId)
    {
        if (string.IsNullOrWhiteSpace(playerId)) return null;
        lock (gate)
        {
            var ordered = OrderLeaderboard(GetLanguagePlayers(language).Values).ToArray();
            var index = Array.FindIndex(ordered, entry =>
                string.Equals(entry.PlayerId, playerId, StringComparison.Ordinal));
            return index < 0 ? null : (ordered[index], index + 1);
        }
    }

    private static IOrderedEnumerable<RatingEntry> OrderLeaderboard(IEnumerable<RatingEntry> players) =>
        players.OrderByDescending(p => p.Rating)
            .ThenByDescending(p => p.Wins)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Applies a match exactly once. winnerSeat is 0, 1, or -1 for a draw.</summary>
    public RatingUpdate RecordMatch(
        string language,
        string matchId,
        string firstId, string firstName,
        string secondId, string secondName,
        int winnerSeat)
    {
        lock (gate)
        {
            // Keep the identity directory for authentication, but store Elo and match statistics
            // in a separate ledger for each language.
            GetOrCreate(firstId, firstName);
            GetOrCreate(secondId, secondName);
            var players = GetLanguagePlayers(language);
            var first = GetOrCreate(players, firstId, firstName);
            var second = GetOrCreate(players, secondId, secondName);
            if (string.Equals(firstId, secondId, StringComparison.Ordinal))
                return new RatingUpdate(first, 0, second, 0);
            if (!state.CompletedMatches.Add(matchId))
                return new RatingUpdate(first, 0, second, 0);

            var firstDelta = 0;
            if (winnerSeat is 0 or 1)
            {
                var expectedFirst = 1.0 / (1.0 + Math.Pow(10.0, (second.Rating - first.Rating) / 400.0));
                var actualFirst = winnerSeat == 0 ? 1.0 : 0.0;
                firstDelta = (int)Math.Round(KFactor * (actualFirst - expectedFirst), MidpointRounding.AwayFromZero);
            }

            first = first with
            {
                Rating = first.Rating + firstDelta,
                Wins = first.Wins + (winnerSeat == 0 ? 1 : 0),
                Losses = first.Losses + (winnerSeat == 1 ? 1 : 0),
                Draws = first.Draws + (winnerSeat == -1 ? 1 : 0),
            };
            second = second with
            {
                Rating = second.Rating - firstDelta,
                Wins = second.Wins + (winnerSeat == 1 ? 1 : 0),
                Losses = second.Losses + (winnerSeat == 0 ? 1 : 0),
                Draws = second.Draws + (winnerSeat == -1 ? 1 : 0),
            };
            players[firstId] = first;
            players[secondId] = second;
            Save();
            return new RatingUpdate(first, firstDelta, second, -firstDelta);
        }
    }

    private Dictionary<string, RatingEntry> GetLanguagePlayers(string language)
    {
        if (!Tiles.IsLanguage(language))
            throw new ArgumentException($"Unsupported rating language: {language}", nameof(language));

        if (!state.LanguagePlayers.TryGetValue(language, out var players))
        {
            players = new Dictionary<string, RatingEntry>(StringComparer.Ordinal);
            state.LanguagePlayers[language] = players;
        }

        return players;
    }

    private static RatingEntry GetOrCreate(
        Dictionary<string, RatingEntry> players, string playerId, string name)
    {
        if (players.TryGetValue(playerId, out var existing))
        {
            if (existing.Name == name || string.IsNullOrWhiteSpace(name)) return existing;
            var renamed = existing with { Name = name };
            players[playerId] = renamed;
            return renamed;
        }

        var created = new RatingEntry(playerId, string.IsNullOrWhiteSpace(name) ? "Player" : name,
            InitialRating, 0, 0, 0);
        players[playerId] = created;
        return created;
    }

    private RatingEntry GetOrCreate(string playerId, string name)
    {
        if (state.Players.TryGetValue(playerId, out var existing))
        {
            if (existing.Name == name || string.IsNullOrWhiteSpace(name)) return existing;
            var renamed = existing with { Name = name };
            state.Players[playerId] = renamed;
            return renamed;
        }

        var created = new RatingEntry(playerId, string.IsNullOrWhiteSpace(name) ? "Player" : name,
            InitialRating, 0, 0, 0);
        state.Players[playerId] = created;
        return created;
    }

    private static RatingStoreState ResetTestResults(RatingStoreState previous)
    {
        // Keep account identity mappings and hashed bearer sessions, but discard all test ratings.
        return new RatingStoreState
        {
            Players = previous.Players.ToDictionary(
                pair => pair.Key,
                pair => new RatingEntry(pair.Key,
                    string.IsNullOrWhiteSpace(pair.Value.Name) ? "Player" : pair.Value.Name,
                    InitialRating, 0, 0, 0),
                StringComparer.Ordinal),
            VkAccounts = new Dictionary<string, string>(previous.VkAccounts, StringComparer.Ordinal),
            SessionTokens = new Dictionary<string, string>(previous.SessionTokens, StringComparer.Ordinal),
            LanguagePlayers = new Dictionary<string, Dictionary<string, RatingEntry>>(StringComparer.Ordinal),
            CompletedMatches = new HashSet<string>(StringComparer.Ordinal),
        };
    }

    private void Save() => database.Save("ratings-v2", state);
}

public sealed class RatingStoreState
{
    public RatingStoreState() { }
    public Dictionary<string, RatingEntry> Players { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> CompletedMatches { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, RatingEntry>> LanguagePlayers { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> VkAccounts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> SessionTokens { get; set; } = new(StringComparer.Ordinal);
}
