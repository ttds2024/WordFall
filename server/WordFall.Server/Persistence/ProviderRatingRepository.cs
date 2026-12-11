using System.Data;
using Microsoft.EntityFrameworkCore;
using WordFall.Server;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

/// <summary>Provider-local Elo and match-history persistence backed only by EF Core.</summary>
public sealed class ProviderRatingRepository(ProviderDbContextFactory databases) : IProviderRatingRepository
{
    private const int InitialRating = 1500;
    private const int KFactor = 32;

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

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var firstPlayer = await db.Players.SingleOrDefaultAsync(x => x.PlayerId == firstId, cancellationToken)
            ?? throw new InvalidOperationException("The first player does not exist in this provider database.");
        var secondPlayer = await db.Players.SingleOrDefaultAsync(x => x.PlayerId == secondId, cancellationToken)
            ?? throw new InvalidOperationException("The second player does not exist in this provider database.");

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
            .Select(x => new RatingEntry(x.PlayerId, x.DisplayName, x.Rating, x.Wins, x.Losses, x.Draws))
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
            .Select(x => new RatingEntry(x.PlayerId, x.DisplayName, x.Rating, x.Wins, x.Losses, x.Draws))
            .ToListAsync(cancellationToken);
        var index = ordered.FindIndex(x => x.PlayerId == playerId);
        return index < 0 ? null : (ordered[index], index + 1);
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
