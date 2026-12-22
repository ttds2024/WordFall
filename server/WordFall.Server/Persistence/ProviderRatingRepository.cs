using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WordFall.Server;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

/// <summary>Provider-local Elo and match-history persistence backed only by EF Core.</summary>
public sealed class ProviderRatingRepository(ProviderDbContextFactory databases) : IProviderRatingRepository
{
    private const int InitialRating = 1500;
    private const int KFactor = 32;

    private const int MaxTransactionAttempts = 5;

    public async Task<RatingUpdate> RecordMatchAsync(
        string provider, string language, string matchId,
        string firstId, string firstName, string secondId, string secondName,
        int winnerSeat, CancellationToken cancellationToken = default)
    {
        if (!Tiles.IsLanguage(language)) throw new ArgumentException("Unsupported language.", nameof(language));
        if (string.IsNullOrWhiteSpace(matchId) || matchId.Length > 64)
            throw new ArgumentException("A valid match ID is required.", nameof(matchId));
        if (winnerSeat is not (-1 or 0 or 1))
            throw new ArgumentOutOfRangeException(nameof(winnerSeat));
        if (firstId == secondId)
            throw new ArgumentException("A match must contain two distinct players.");

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await RecordMatchAttemptAsync(provider, language, matchId,
                    firstId, firstName, secondId, secondName, winnerSeat, cancellationToken);
            }
            catch (Exception exception) when (
                attempt < MaxTransactionAttempts && IsRetryableTransactionFailure(exception))
            {
                // PostgreSQL requires retrying the complete transaction, including all reads
                // and Elo calculations. The next attempt creates a fresh DbContext below.
                var exponentialDelayMs = 25 * (1 << (attempt - 1));
                await Task.Delay(
                    TimeSpan.FromMilliseconds(exponentialDelayMs + Random.Shared.Next(0, 26)),
                    cancellationToken);
            }
            catch (DbUpdateException exception) when (IsCompletedMatchDuplicate(exception))
            {
                // A concurrent duplicate MatchId may win the unique-key race before the
                // Serializable read detects it. The losing transaction is rolled back by
                // disposal; return the already committed ratings without applying Elo twice.
                return await GetAlreadyCompletedResultAsync(
                    provider, language, matchId, firstId, secondId, cancellationToken);
            }
        }
    }

    private async Task<RatingUpdate> RecordMatchAttemptAsync(
        string provider, string language, string matchId,
        string firstId, string firstName, string secondId, string secondName,
        int winnerSeat, CancellationToken cancellationToken)
    {
        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);

        // Player rows are stable per-account mutexes: lock both in a deterministic order
        // before reading or creating rating rows. Matches with shared players serialize,
        // while matches involving different players remain independent. ReadCommitted then
        // sees the latest committed rating after waiting for the row locks.
        var firstLockId = string.CompareOrdinal(firstId, secondId) < 0 ? firstId : secondId;
        var secondLockId = string.Equals(firstLockId, firstId, StringComparison.Ordinal) ? secondId : firstId;

        var firstLocked = await LockPlayerAsync(db, firstLockId, cancellationToken)
            ?? throw new InvalidOperationException("A match player does not exist in this provider database.");
        var secondLocked = await LockPlayerAsync(db, secondLockId, cancellationToken)
            ?? throw new InvalidOperationException("A match player does not exist in this provider database.");

        var firstPlayer = string.Equals(firstLockId, firstId, StringComparison.Ordinal)
            ? firstLocked
            : secondLocked;
        var secondPlayer = string.Equals(firstLockId, firstId, StringComparison.Ordinal)
            ? secondLocked
            : firstLocked;

        var first = await GetOrCreateRatingAsync(db, firstPlayer, language, firstName, cancellationToken);
        var second = await GetOrCreateRatingAsync(db, secondPlayer, language, secondName, cancellationToken);

        if (await db.CompletedMatches.AnyAsync(x => x.MatchId == matchId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new RatingUpdate(ToEntry(first), 0, ToEntry(second), 0);
        }

        var firstDelta = 0;
        if (winnerSeat is 0 or 1)
        {
            var expectedFirst = 1.0 / (1.0 + Math.Pow(10.0, (second.Rating - first.Rating) / 400.0));
            var actualFirst = winnerSeat == 0 ? 1.0 : 0.0;
            firstDelta = (int)Math.Round(KFactor * (actualFirst - expectedFirst), MidpointRounding.AwayFromZero);
        }

        first.Rating += firstDelta;
        first.Wins += winnerSeat == 0 ? 1 : 0;
        first.Losses += winnerSeat == 1 ? 1 : 0;
        first.Draws += winnerSeat == -1 ? 1 : 0;

        second.Rating -= firstDelta;
        second.Wins += winnerSeat == 1 ? 1 : 0;
        second.Losses += winnerSeat == 0 ? 1 : 0;
        second.Draws += winnerSeat == -1 ? 1 : 0;

        db.CompletedMatches.Add(new CompletedMatchEntity
        {
            MatchId = matchId,
            Language = language,
            FirstPlayerId = firstId,
            SecondPlayerId = secondId,
            WinnerSeat = winnerSeat,
            CompletedAtUtc = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RatingUpdate(ToEntry(first), firstDelta, ToEntry(second), -firstDelta);
    }

    private async Task<RatingUpdate> GetAlreadyCompletedResultAsync(
        string provider, string language, string matchId,
        string firstId, string secondId, CancellationToken cancellationToken)
    {
        await using var db = databases.Create(provider);
        var completed = await db.CompletedMatches.AsNoTracking()
            .SingleOrDefaultAsync(x => x.MatchId == matchId, cancellationToken)
            ?? throw new InvalidOperationException(
                "A completed-match uniqueness conflict occurred, but the match record could not be found.");

        if (completed.Language != language ||
            completed.FirstPlayerId != firstId ||
            completed.SecondPlayerId != secondId)
            throw new InvalidOperationException("The match ID is already associated with a different match.");

        var first = await db.PlayerRatings.AsNoTracking().SingleAsync(
            x => x.PlayerId == firstId && x.Language == language, cancellationToken);
        var second = await db.PlayerRatings.AsNoTracking().SingleAsync(
            x => x.PlayerId == secondId && x.Language == language, cancellationToken);
        return new RatingUpdate(ToEntry(first), 0, ToEntry(second), 0);
    }

    private static bool IsRetryableTransactionFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres &&
                postgres.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
                return true;
        }

        return false;
    }

    private static bool IsCompletedMatchDuplicate(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
                return postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                    postgres.ConstraintName == "completed_matches_pkey";
        }

        return false;
    }

    public async Task<IReadOnlyList<RatingEntry>> GetLeaderboardAsync(
        string provider, string language, int limit = 50, CancellationToken cancellationToken = default)
    {
        if (!Tiles.IsLanguage(language)) throw new ArgumentException("Unsupported language.", nameof(language));
        await using var db = databases.Create(provider);
        var entries = await db.PlayerRatings.AsNoTracking()
            .Where(x => x.Language == language)
            .OrderByDescending(x => x.Rating)
            .ThenByDescending(x => x.Wins)
            .ThenBy(x => x.DisplayName)
            .Take(Math.Clamp(limit, 1, 100))
            .Select(x => new RatingEntry(x.PlayerId, x.DisplayName, x.Rating, x.Wins, x.Losses, x.Draws, x.Player.AvatarUrl))
            .ToListAsync(cancellationToken);
        return entries;
    }

    public async Task<(RatingEntry Entry, int Rank)?> GetLeaderboardPositionAsync(
        string provider, string language, string playerId, CancellationToken cancellationToken = default)
    {
        if (!Tiles.IsLanguage(language) || string.IsNullOrWhiteSpace(playerId)) return null;
        await using var db = databases.Create(provider);
        var ordered = await db.PlayerRatings.AsNoTracking()
            .Where(x => x.Language == language)
            .OrderByDescending(x => x.Rating)
            .ThenByDescending(x => x.Wins)
            .ThenBy(x => x.DisplayName)
            .Select(x => new RatingEntry(x.PlayerId, x.DisplayName, x.Rating, x.Wins, x.Losses, x.Draws, x.Player.AvatarUrl))
            .ToListAsync(cancellationToken);
        var index = ordered.FindIndex(x => x.PlayerId == playerId);
        return index < 0 ? null : (ordered[index], index + 1);
    }

    private static async Task<PlayerEntity?> LockPlayerAsync(
        ProviderDbContext db, string playerId, CancellationToken cancellationToken)
    {
        // ToListAsync executes the row-lock statement without composing a LINQ wrapper
        // around it, preserving PostgreSQL's row-locking semantics.
        var rows = await db.Players
            .FromSqlInterpolated($"SELECT * FROM players WHERE player_id = {playerId} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    private static async Task<PlayerRatingEntity> GetOrCreateRatingAsync(
        ProviderDbContext db, PlayerEntity player, string language, string? displayName,
        CancellationToken cancellationToken)
    {
        var cleanName = CleanName(displayName, player.DisplayName);
        if (!string.IsNullOrWhiteSpace(cleanName) && player.DisplayName != cleanName)
        {
            player.DisplayName = cleanName;
            player.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        var rating = await db.PlayerRatings.SingleOrDefaultAsync(
            x => x.PlayerId == player.PlayerId && x.Language == language, cancellationToken);
        if (rating is not null)
        {
            rating.DisplayName = cleanName;
            return rating;
        }

        rating = new PlayerRatingEntity
        {
            PlayerId = player.PlayerId,
            Language = language,
            DisplayName = cleanName,
            Rating = InitialRating
        };
        db.PlayerRatings.Add(rating);
        return rating;
    }

    private static RatingEntry ToEntry(PlayerRatingEntity rating) =>
        new(rating.PlayerId, rating.DisplayName, rating.Rating, rating.Wins, rating.Losses, rating.Draws);

    private static string CleanName(string? value, string fallback)
    {
        var clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > 64) clean = clean[..64];
        return string.IsNullOrWhiteSpace(clean) ? fallback : clean;
    }
}
