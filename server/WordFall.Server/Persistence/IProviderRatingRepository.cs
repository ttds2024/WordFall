namespace WordFall.Server.Persistence;

/// <summary>Provider-scoped rating persistence contract used by matchmaking and API handlers.</summary>
public interface IProviderRatingRepository
{
    Task<RatingUpdate> RecordMatchAsync(
        string provider, string language, string matchId,
        string firstId, string firstName, string secondId, string secondName,
        int winnerSeat, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RatingEntry>> GetLeaderboardAsync(
        string provider, string language, int limit = 50, CancellationToken cancellationToken = default);

    Task<(RatingEntry Entry, int Rank)?> GetLeaderboardPositionAsync(
        string provider, string language, string playerId, CancellationToken cancellationToken = default);
}
