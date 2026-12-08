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

        Assert.Equal(1516, result.First.Rating);
        Assert.Equal(1484, result.Second.Rating);
        Assert.Equal(16, result.FirstDelta);
        Assert.Equal(-16, result.SecondDelta);

        var reloaded = new RatingStore(PathName);
        Assert.Equal(1516, reloaded.GetLeaderboard().Single(p => p.Name == "Alice").Rating);
        Assert.Equal(1484, reloaded.GetLeaderboard().Single(p => p.Name == "Bob").Rating);
    }

    [Fact]
    public void DrawDoesNotChangeRatings()
    {
        var store = new RatingStore(PathName);
        var result = store.RecordMatch("draw-1", "alice", "Alice", "bob", "Bob", -1);

        Assert.Equal(1500, result.First.Rating);
        Assert.Equal(1500, result.Second.Rating);
        Assert.Equal(1, result.First.Draws);
        Assert.Equal(1, result.Second.Draws);
    }

    [Fact]
    public void SameMatchCannotBeAppliedTwice()
    {
        var store = new RatingStore(PathName);
        store.RecordMatch("same-id", "alice", "Alice", "bob", "Bob", 0);
        var duplicate = store.RecordMatch("same-id", "alice", "Alice", "bob", "Bob", 0);

        Assert.Equal(1516, duplicate.First.Rating);
        Assert.Equal(1484, duplicate.Second.Rating);
        Assert.Equal(0, duplicate.FirstDelta);
        Assert.Equal(1, duplicate.First.Wins);
    }

    [Fact]
    public void VkAccountKeepsOneRatingAcrossIndependentSessionsAndRestarts()
    {
        var store = new RatingStore(PathName);
        store.RecordMatch("old-guest-match",
            "11111111111141118111111111111111", "Guest Alice",
            "22222222222242228222222222222222", "Opponent", 0);
        var phoneSession = store.CreateVkSession("vk-user-42", "Ivan Petrov",
            "11111111111141118111111111111111");
        var opponent = store.CreateVkSession("vk-opponent-7", "Opponent");
        store.RecordMatch("cross-device-match", phoneSession.PlayerId, phoneSession.Name,
            opponent.PlayerId, opponent.Name, 0);

        var desktopSession = store.CreateVkSession("vk-user-42", "Ivan Petrov");
        Assert.Equal("11111111111141118111111111111111", phoneSession.PlayerId);
        Assert.Equal(phoneSession.PlayerId, desktopSession.PlayerId);
        Assert.True(store.IsLinkedPlayerId(phoneSession.PlayerId));
        Assert.False(store.IsLinkedPlayerId("33333333333343338333333333333333"));
        Assert.Equal(1531, desktopSession.Rating);

        var reloaded = new RatingStore(PathName);
        Assert.True(reloaded.TryResolveSessionToken(phoneSession.SessionToken, out var fromPhone));
        Assert.True(reloaded.TryResolveSessionToken(desktopSession.SessionToken, out var fromDesktop));
        Assert.Equal(fromPhone.PlayerId, fromDesktop.PlayerId);
        Assert.Equal(1531, fromPhone.Rating);
        Assert.Equal(1531, fromDesktop.Rating);
    }

    [Fact]
    public void UnknownSessionTokenCannotResolveAnAccount()
    {
        var store = new RatingStore(PathName);
        Assert.False(store.TryResolveSessionToken("not-a-session", out _));
    }

    public void Dispose() => Directory.Delete(directory, true);
}
