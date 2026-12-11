using Npgsql;
using WordFall.Server;

namespace WordFall.Server.Tests;

public sealed class DailyChallengeStoreTests : IDisposable
{
    private static string? ConnectionString => Environment.GetEnvironmentVariable("WORDFALL_TEST_POSTGRES");
    private PostgresStateStore? database;
    private string? schema;

    private DailyChallengeStore CreateStore()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            throw new Xunit.Sdk.SkipException("Set WORDFALL_TEST_POSTGRES to run PostgreSQL integration tests.");

        schema = "wordfall_daily_test_" + Guid.NewGuid().ToString("N");
        using (var admin = new NpgsqlConnection(ConnectionString))
        {
            admin.Open();
            using var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin);
            create.ExecuteNonQuery();
        }

        var builder = new NpgsqlConnectionStringBuilder(ConnectionString) { SearchPath = schema };
        database = new PostgresStateStore(builder.ConnectionString);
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

        Assert.Equal(1200, store.Submit(first)!.Score);
        Assert.Equal(1200, store.Submit(first with { Score = 900 })!.Score);
        Assert.Equal(1500, store.Submit(first with { Score = 1500 })!.Score);

        var reloaded = new DailyChallengeStore(database!);
        Assert.Equal(1500, reloaded.GetLeaderboard(today, "en").Single().Score);
        Assert.Empty(reloaded.GetLeaderboard(today, "ru"));
    }

    [Fact]
    public void RejectsExpiredDayUnsupportedLanguageAndUnboundedScores()
    {
        var store = CreateStore();
        var today = DailyChallengeStore.Today("en").Date;
        Assert.Null(store.Submit(new DailyChallengeSubmission("p", "P", 10, "en", "2020-01-01")));
        Assert.Null(store.Submit(new DailyChallengeSubmission("p", "P", 10, "fr", today)));
        Assert.Null(store.Submit(new DailyChallengeSubmission("p", "P", 1_000_001, "en", today)));
    }

    [Fact]
    public void StartsWithEmptyResultsInsteadOfImportingLegacyTestScores()
    {
        var store = CreateStore();
        var today = DailyChallengeStore.Today("en").Date;
        Assert.Empty(store.GetLeaderboard(today, "en"));
    }

    public void Dispose()
    {
        if (database is not null)
            database.DisposeAsync().AsTask().GetAwaiter().GetResult();
        if (schema is null || string.IsNullOrWhiteSpace(ConnectionString)) return;
        using var admin = new NpgsqlConnection(ConnectionString);
        admin.Open();
        using var drop = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE", admin);
        drop.ExecuteNonQuery();
    }
}
