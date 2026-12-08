using System.Text.Json;

namespace WordFall.Server;

public sealed record RatingEntry(
    string PlayerId, string Name, int Rating, int Wins, int Losses, int Draws);

public sealed record RatingUpdate(RatingEntry First, int FirstDelta, RatingEntry Second, int SecondDelta);

/// <summary>Persistent, server-authoritative Elo ratings for guest PvP identities.</summary>
public sealed class RatingStore
{
    public const int InitialRating = 1500;
    private const int KFactor = 32;
    private readonly object gate = new();
    private readonly string path;
    private readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };
    private RatingStoreState state;

    public RatingStore(string path)
    {
        this.path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        state = Load();
    }

    public RatingEntry GetRating(string playerId, string name)
    {
        lock (gate) return GetOrCreate(playerId, name);
    }

    public IReadOnlyList<RatingEntry> GetLeaderboard(int limit = 50)
    {
        lock (gate)
            return state.Players.Values
                .OrderByDescending(p => p.Rating)
                .ThenByDescending(p => p.Wins)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Clamp(limit, 1, 100))
                .ToArray();
    }

    /// <summary>Applies a match exactly once. winnerSeat is 0, 1, or -1 for a draw.</summary>
    public RatingUpdate RecordMatch(
        string matchId,
        string firstId, string firstName,
        string secondId, string secondName,
        int winnerSeat)
    {
        lock (gate)
        {
            var first = GetOrCreate(firstId, firstName);
            var second = GetOrCreate(secondId, secondName);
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
            state.Players[firstId] = first;
            state.Players[secondId] = second;
            Save();
            return new RatingUpdate(first, firstDelta, second, -firstDelta);
        }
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

    private RatingStoreState Load()
    {
        if (!File.Exists(path)) return new RatingStoreState();
        try
        {
            return JsonSerializer.Deserialize<RatingStoreState>(File.ReadAllText(path), json) ?? new RatingStoreState();
        }
        catch (JsonException)
        {
            throw new InvalidOperationException($"Rating database at '{path}' is not valid JSON; refusing to overwrite it.");
        }
    }

    private void Save()
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, json));
        File.Move(temp, path, true);
    }

}

public sealed class RatingStoreState
{
    public RatingStoreState() { }
    public Dictionary<string, RatingEntry> Players { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> CompletedMatches { get; set; } = new(StringComparer.Ordinal);
}
