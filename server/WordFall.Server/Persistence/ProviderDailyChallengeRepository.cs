using System.Data;
using Microsoft.EntityFrameworkCore;
using WordFall.Server;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

/// <summary>Provider-local Daily Challenge scores; identity always comes from the authenticated session.</summary>
public sealed class ProviderDailyChallengeRepository(ProviderDbContextFactory databases)
{
    public async Task<DailyChallengeEntry?> SubmitAsync(
        string provider, string playerId, int score, string language, string date,
        CancellationToken cancellationToken = default)
    {
        if (!PlayerProviders.IsSupported(provider) || !Tiles.IsLanguage(language) ||
            !DateOnly.TryParseExact(date, "yyyy-MM-dd", out _) ||
            score is < 0 or > 1_000_000)
            return null;

        var today = DailyChallengeSchedule.Today(language).Date;
        if (!string.Equals(date, today, StringComparison.Ordinal)) return null;

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var player = await db.Players.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        if (player is null) return null;

        var entry = await db.DailyChallengeScores.SingleOrDefaultAsync(
            x => x.ChallengeDate == date && x.Language == language && x.PlayerId == playerId,
            cancellationToken);

        if (entry is null)
        {
            entry = new DailyChallengeScoreEntity
            {
                ChallengeDate = date,
                Language = language,
                PlayerId = playerId,
                DisplayName = player.DisplayName,
                Score = score,
                SubmittedAtUtc = DateTimeOffset.UtcNow
            };
            db.DailyChallengeScores.Add(entry);
        }
        else if (score > entry.Score)
        {
            entry.Score = score;
            entry.DisplayName = player.DisplayName;
            entry.SubmittedAtUtc = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new DailyChallengeEntry(entry.PlayerId, entry.DisplayName, entry.Score, entry.Language, entry.ChallengeDate, player.AvatarUrl);
    }

    public async Task<IReadOnlyList<DailyChallengeEntry>> GetLeaderboardAsync(
        string provider, string date, string language, int limit = 10,
        CancellationToken cancellationToken = default)
    {
        if (!PlayerProviders.IsSupported(provider) || !Tiles.IsLanguage(language) ||
            !DateOnly.TryParseExact(date, "yyyy-MM-dd", out _))
            return [];

        await using var db = databases.Create(provider);
        return await db.DailyChallengeScores.AsNoTracking()
            .Where(x => x.ChallengeDate == date && x.Language == language)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.DisplayName)
            .Take(Math.Clamp(limit, 1, 100))
            .Select(x => new DailyChallengeEntry(x.PlayerId, x.DisplayName, x.Score, x.Language, x.ChallengeDate, x.Player.AvatarUrl))
            .ToListAsync(cancellationToken);
    }

    public async Task<(DailyChallengeEntry Entry, int Rank)?> GetPlayerPositionAsync(
        string provider, string playerId, string date, string language,
        CancellationToken cancellationToken = default)
    {
        if (!PlayerProviders.IsSupported(provider) || !Tiles.IsLanguage(language) ||
            !DateOnly.TryParseExact(date, "yyyy-MM-dd", out _))
            return null;

        await using var db = databases.Create(provider);
        var entry = await db.DailyChallengeScores.AsNoTracking()
            .Where(x => x.ChallengeDate == date && x.Language == language && x.PlayerId == playerId)
            .Select(x => new DailyChallengeEntry(x.PlayerId, x.DisplayName, x.Score, x.Language, x.ChallengeDate, x.Player.AvatarUrl))
            .SingleOrDefaultAsync(cancellationToken);
        if (entry is null) return null;

        // Equal scores share a rank; names only determine their visual ordering in the list.
        var playersAhead = await db.DailyChallengeScores.CountAsync(
            x => x.ChallengeDate == date && x.Language == language && x.Score > entry.Score,
            cancellationToken);
        return (entry, playersAhead + 1);
    }
}
