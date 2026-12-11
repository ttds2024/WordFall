using WordFall.Server;

namespace WordFall.Server.Tests;

public sealed class DailyChallengeStoreTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("wordfall-daily-").FullName;
    private static string? ConnectionString => Environment.GetEnvironmentVariable("WORDFALL_TEST_POSTGRES");
    private DailyChallengeStore CreateStore()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            throw new InvalidOperationException("Set WORDFALL_TEST_POSTGRES to run PostgreSQL integration tests.");
        var database = new PostgresStateStore(ConnectionString);
        database.InitializeAsync().GetAwaiter().GetResult();
        return new DailyChallengeStore(database);
    }

    [Fact]
    public void SameUtcDateAndLanguageProduceSameSeedButLanguagesDiffer()
    {
        var instant = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var first = DailyChallengeStore.Today("en", instant);
        var second = DailyChallengeStore.Today("en", instant.AddHours(8));
        var russian = DailyChallengeStore.Today("ru", instant);

        Assert.Equal(first, second);
        Assert.NotEqual(first.Seed, russian.Seed);
    }

    [Fact]
    public void KeepsOnlyBestScorePerPlayerDayAndLanguageAndPersists()
    {
        var store = CreateStore();
        var today = DailyChallengeStore.Today("en").Date;
        var first = new DailyChallengeSubmission("player-1", "Alice", 1200, "en", today);
        var lower = first with { Score = 900 };
        var better = first with { Score = 1500 };

        Assert.Equal(1200, store.Submit(first)!.Score);
        Assert.Equal(1200, store.Submit(lower)!.Score);
        Assert.Equal(1500, store.Submit(better)!.Score);

        var reloaded = new DailyChallengeStore(PathName);
        Assert.Equal(1500, reloaded.GetLeaderboard(today, "en").Single().Score);
        Assert.Empty(reloaded.GetLeaderboard(today, "ru"));
    }

    [Fact]
    public void RejectsExpiredDayUnsupportedLanguageAndUnboundedScores()
    {
        var store = new DailyChallengeStore(PathName);
        var today = DailyChallengeStore.Today("en").Date;
        Assert.Null(store.Submit(new DailyChallengeSubmission("p", "P", 10, "en", "2020-01-01")));
        Assert.Null(store.Submit(new DailyChallengeSubmission("p", "P", 10, "fr", today)));
        Assert.Null(store.Submit(new DailyChallengeSubmission("p", "P", 1_000_001, "en", today)));
    }

    public void Dispose() { }
}
