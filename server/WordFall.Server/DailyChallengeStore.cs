using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WordFall.Server;

public sealed record DailyChallengeEntry(string PlayerId, string Name, int Score, string Language, string Date);
public sealed record DailyChallengeSubmission(string PlayerId, string Name, int Score, string Language, string Date);

/// <summary>Best Daily Challenge scores, isolated by UTC day and dictionary language.</summary>
public sealed class DailyChallengeStore
{
    private readonly object gate = new();
    private readonly string path;
    private readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private State state;

    public DailyChallengeStore(string path)
    {
        this.path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        state = Load();
    }

    public static (string Date, uint Seed) Today(string language, DateTimeOffset? now = null)
    {
        var date = (now ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-dd");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"wordfall-daily-v1:{date}:{language}"));
        return (date, BitConverter.ToUInt32(bytes, 0));
    }

    public DailyChallengeEntry? Submit(DailyChallengeSubmission submission)
    {
        if (submission.Language is not ("en" or "ru") ||
            submission.Date is null || !DateOnly.TryParseExact(submission.Date, "yyyy-MM-dd", out _) ||
            submission.PlayerId is null || submission.PlayerId.Length is < 1 or > 128 ||
            submission.Name is { Length: > 64 } ||
            submission.Score is < 0 or > 1_000_000)
            return null;

        var today = Today(submission.Language).Date;
        if (submission.Date != today) return null;

        lock (gate)
        {
            var key = $"{submission.Date}:{submission.Language}:{submission.PlayerId}";
            if (!state.Best.TryGetValue(key, out var previous) || submission.Score > previous.Score)
            {
                state.Best[key] = new DailyChallengeEntry(
                    submission.PlayerId,
                    string.IsNullOrWhiteSpace(submission.Name) ? "Player" : submission.Name.Trim(),
                    submission.Score,
                    submission.Language,
                    submission.Date);
                Save();
            }
            return state.Best[key];
        }
    }

    public IReadOnlyList<DailyChallengeEntry> GetLeaderboard(string date, string language, int limit = 50)
    {
        if (language is not ("en" or "ru") || !DateOnly.TryParseExact(date, "yyyy-MM-dd", out _))
            return [];
        lock (gate)
            return state.Best.Values
                .Where(x => x.Date == date && x.Language == language)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Clamp(limit, 1, 100))
                .ToArray();
    }

    private State Load()
    {
        if (!File.Exists(path)) return new State();
        try { return JsonSerializer.Deserialize<State>(File.ReadAllText(path), json) ?? new State(); }
        catch (JsonException)
        {
            throw new InvalidOperationException($"Daily Challenge database at '{path}' is not valid JSON; refusing to overwrite it.");
        }
    }

    private void Save()
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, json));
        File.Move(temp, path, true);
    }

    public sealed class State
    {
        public Dictionary<string, DailyChallengeEntry> Best { get; set; } = new(StringComparer.Ordinal);
    }
}
