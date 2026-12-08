using WordFall.Server;

namespace WordFall.Server.Tests;

public sealed class RatingStoreTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("wordfall-ratings-").FullName;
    private string PathName => Path.Combine(directory, "ratings.json");

    [Fact]
    public void WinnerGainsAndLoserLosesEloPointsAndPersists()
    {
        var store = new RatingStore(PathName);
        var result = store.RecordMatch("match-1", "alice", "Alice", "bob", "Bob", 0);

        Assert.Equal(1016, result.First.Rating);
        Assert.Equal(984, result.Second.Rating);
        Assert.Equal(16, result.FirstDelta);
        Assert.Equal(-16, result.SecondDelta);

        var reloaded = new RatingStore(PathName);
        Assert.Equal(1016, reloaded.GetLeaderboard().Single(p => p.Name == "Alice").Rating);
        Assert.Equal(984, reloaded.GetLeaderboard().Single(p => p.Name == "Bob").Rating);
    }

    [Fact]
    public void DrawDoesNotChangeRatings()
    {
        var store = new RatingStore(PathName);
        var result = store.RecordMatch("draw-1", "alice", "Alice", "bob", "Bob", -1);

        Assert.Equal(1000, result.First.Rating);
        Assert.Equal(1000, result.Second.Rating);
        Assert.Equal(1, result.First.Draws);
        Assert.Equal(1, result.Second.Draws);
    }

    [Fact]
    public void SameMatchCannotBeAppliedTwice()
    {
        var store = new RatingStore(PathName);
        store.RecordMatch("same-id", "alice", "Alice", "bob", "Bob", 0);
        var duplicate = store.RecordMatch("same-id", "alice", "Alice", "bob", "Bob", 0);

        Assert.Equal(1016, duplicate.First.Rating);
        Assert.Equal(984, duplicate.Second.Rating);
        Assert.Equal(0, duplicate.FirstDelta);
        Assert.Equal(1, duplicate.First.Wins);
    }

    public void Dispose() => Directory.Delete(directory, true);
}
