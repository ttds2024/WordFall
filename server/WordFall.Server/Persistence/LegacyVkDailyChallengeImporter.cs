using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace WordFall.Server.Persistence;

public sealed record LegacyVkDailyChallengeImportReport(
    int ScoresImported, int ScoresAlreadyPresent, IReadOnlyList<string> UnmappedPlayerIds)
{
    public int UnmappedPlayersSkipped => UnmappedPlayerIds.Count;
}

/// <summary>
/// Imports the old shared JSON Daily Challenge file into the VK database only for PlayerIds
/// backed by VK identities. Rows without explicit VK provenance are reported and left untouched.
/// </summary>
public static class LegacyVkDailyChallengeImporter
{
    private const string RequiredMigration = "202612110001_InitialProviderSchema";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class LegacyState
    {
        public Dictionary<string, LegacyEntry> Best { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class LegacyEntry
    {
        public string PlayerId { get; set; } = "";
        public string Name { get; set; } = "Player";
        public int Score { get; set; }
        public string Language { get; set; } = "";
        public string Date { get; set; } = "";
    }

    public static async Task<LegacyVkDailyChallengeImportReport> ImportAsync(
        string legacyFilePath, string vkConnectionString,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(legacyFilePath) || !File.Exists(legacyFilePath))
            throw new FileNotFoundException("Legacy Daily Challenge JSON file was not found.", legacyFilePath);
        if (string.IsNullOrWhiteSpace(vkConnectionString))
            throw new ArgumentException("VK destination connection string is required.", nameof(vkConnectionString));

        await using var file = File.OpenRead(legacyFilePath);
        var legacy = await JsonSerializer.DeserializeAsync<LegacyState>(file, JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("Legacy Daily Challenge file is empty or invalid.");

        var options = new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(vkConnectionString).Options;
        await using var db = new ProviderDbContext(options);
        var applied = await db.Database.GetAppliedMigrationsAsync(cancellationToken);
        if (!applied.Contains(RequiredMigration, StringComparer.Ordinal))
            throw new InvalidOperationException(
                $"VK database must have migration {RequiredMigration} applied before importing Daily Challenge scores.");

        var vkPlayerIds = await db.ExternalIdentities.AsNoTracking()
            .Select(x => x.PlayerId).Distinct().ToHashSetAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);

        var imported = 0;
        var alreadyPresent = 0;
        var unmapped = new HashSet<string>(StringComparer.Ordinal);
        var rows = legacy.Best.Values.ToArray();
        var duplicateKeys = rows
            .GroupBy(x => (x.Date, x.Language, x.PlayerId))
            .Where(group => group.Count() > 1)
            .ToArray();
        if (duplicateKeys.Length > 0)
            throw new InvalidOperationException("Legacy Daily Challenge file contains duplicate player/date/language rows.");

        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.PlayerId) || row.PlayerId.Length > 32 ||
                !DateOnly.TryParseExact(row.Date, "yyyy-MM-dd", out _) ||
                row.Language is not ("en" or "ru") || row.Score is < 0 or > 1_000_000)
                throw new InvalidOperationException("Legacy Daily Challenge file contains an invalid score row.");

            if (!vkPlayerIds.Contains(row.PlayerId))
            {
                unmapped.Add(row.PlayerId);
                continue;
            }

            var existing = await db.DailyChallengeScores.SingleOrDefaultAsync(
                x => x.ChallengeDate == row.Date && x.Language == row.Language && x.PlayerId == row.PlayerId,
                cancellationToken);
            var name = CleanName(row.Name);
            if (existing is null)
            {
                db.DailyChallengeScores.Add(new DailyChallengeScoreEntity
                {
                    ChallengeDate = row.Date,
                    Language = row.Language,
                    PlayerId = row.PlayerId,
                    DisplayName = name,
                    Score = row.Score,
                    SubmittedAtUtc = DateTimeOffset.UtcNow
                });
                imported++;
            }
            else if (existing.Score != row.Score || existing.DisplayName != name)
            {
                throw new InvalidOperationException(
                    $"Daily Challenge conflict for VK PlayerId '{row.PlayerId}', {row.Date}/{row.Language}; refusing to overwrite destination data.");
            }
            else
            {
                alreadyPresent++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new LegacyVkDailyChallengeImportReport(
            imported, alreadyPresent, unmapped.Order(StringComparer.Ordinal).ToArray());
    }

    private static string CleanName(string? value)
    {
        var clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > 64) clean = clean[..64];
        return string.IsNullOrWhiteSpace(clean) ? "Player" : clean;
    }
}
