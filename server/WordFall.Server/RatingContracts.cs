namespace WordFall.Server;

public sealed record RatingEntry(
    string PlayerId, string Name, int Rating, int Wins, int Losses, int Draws, string? AvatarUrl = null);

public sealed record RatingUpdate(RatingEntry First, int FirstDelta, RatingEntry Second, int SecondDelta);

/// <summary>Read-only deserialization contract for legacy JSONB ratings import; never used at runtime.</summary>
public sealed class LegacyRatingState
{
    public LegacyRatingState() { }
    public Dictionary<string, RatingEntry> Players { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> CompletedMatches { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, RatingEntry>> LanguagePlayers { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> VkAccounts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> SessionTokens { get; set; } = new(StringComparer.Ordinal);
}
