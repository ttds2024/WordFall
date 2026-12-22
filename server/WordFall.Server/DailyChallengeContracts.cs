using System.Security.Cryptography;
using System.Text;

namespace WordFall.Server;

public sealed record DailyChallengeEntry(string PlayerId, string Name, int Score, string Language, string Date, string? AvatarUrl = null);
public sealed record DailyChallengeSubmission(string PlayerId, string Name, int Score, string Language, string Date);

/// <summary>Deterministic daily seed schedule; contains no persistence or player state.</summary>
public static class DailyChallengeSchedule
{
    public static (string Date, uint Seed) Today(string language, DateTimeOffset? now = null)
    {
        if (!Tiles.IsLanguage(language)) throw new ArgumentException("Unsupported language.", nameof(language));
        var date = (now ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-dd");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"wordfall-daily-v1:{date}:{language}"));
        return (date, BitConverter.ToUInt32(bytes, 0));
    }
}
