using Npgsql;
using WordFall.Server;

namespace WordFall.Server.Tests;

public sealed class RatingStoreTests : IDisposable
{
    private static string? ConnectionString => Environment.GetEnvironmentVariable("WORDFALL_TEST_POSTGRES");
    private PostgresStateStore? database;
    private string? schema;

    private RatingStore CreateStore()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            throw new Xunit.Sdk.SkipException("Set WORDFALL_TEST_POSTGRES to run PostgreSQL integration tests.");

        schema = "wordfall_test_" + Guid.NewGuid().ToString("N");
        using (var admin = new NpgsqlConnection(ConnectionString))
        {
            admin.Open();
            using var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin);
            create.ExecuteNonQuery();
        }

        var builder = new NpgsqlConnectionStringBuilder(ConnectionString) { SearchPath = schema };
        database = new PostgresStateStore(builder.ConnectionString);
        database.InitializeAsync().GetAwaiter().GetResult();
        return new RatingStore(database);
    }

    [Fact]
    public void WinnerGainsAndLoserLosesEloPointsAndPersists()
    {
        var store = CreateStore();
        var result = store.RecordMatch("en", "match-1", "alice", "Alice", "bob", "Bob", 0);

        Assert.Equal(1516, result.First.Rating);
        Assert.Equal(1484, result.Second.Rating);
        Assert.Equal(16, result.FirstDelta);
        Assert.Equal(-16, result.SecondDelta);

        var reloaded = new RatingStore(database!);
        Assert.Equal(1516, reloaded.GetLeaderboard("en").Single(p => p.Name == "Alice").Rating);
        Assert.Equal(1484, reloaded.GetLeaderboard("en").Single(p => p.Name == "Bob").Rating);
    }

    [Fact]
    public void EloAndMatchStatisticsAreIndependentForEachLanguage()
    {
        var store = CreateStore();
        store.RecordMatch("en", "english-win", "alice", "Alice", "bob", "Bob", 0);
        store.RecordMatch("ru", "russian-loss", "alice", "Alice", "bob", "Bob", 1);

        var englishAlice = store.GetLeaderboard("en").Single(p => p.PlayerId == "alice");
        var russianAlice = store.GetLeaderboard("ru").Single(p => p.PlayerId == "alice");
        var englishBob = store.GetLeaderboard("en").Single(p => p.PlayerId == "bob");
        var russianBob = store.GetLeaderboard("ru").Single(p => p.PlayerId == "bob");

        Assert.Equal(1516, englishAlice.Rating);
        Assert.Equal(1484, russianAlice.Rating);
        Assert.Equal(1484, englishBob.Rating);
        Assert.Equal(1516, russianBob.Rating);
        Assert.Equal(1, englishAlice.Wins);
        Assert.Equal(1, russianAlice.Losses);
        Assert.Equal(1, englishAlice.Wins + englishAlice.Losses + englishAlice.Draws);
        Assert.Equal(1, russianAlice.Wins + russianAlice.Losses + russianAlice.Draws);
    }

    [Fact]
    public void DrawDoesNotChangeRatings()
    {
        var store = CreateStore();
        var result = store.RecordMatch("en", "draw-1", "alice", "Alice", "bob", "Bob", -1);

        Assert.Equal(1500, result.First.Rating);
        Assert.Equal(1500, result.Second.Rating);
        Assert.Equal(1, result.First.Draws);
        Assert.Equal(1, result.Second.Draws);
    }

    [Fact]
    public void SameMatchCannotBeAppliedTwice()
    {
        var store = CreateStore();
        store.RecordMatch("en", "same-id", "alice", "Alice", "bob", "Bob", 0);
        var duplicate = store.RecordMatch("en", "same-id", "alice", "Alice", "bob", "Bob", 0);

        Assert.Equal(1516, duplicate.First.Rating);
        Assert.Equal(1484, duplicate.Second.Rating);
        Assert.Equal(0, duplicate.FirstDelta);
        Assert.Equal(1, duplicate.First.Wins);
    }

    [Fact]
    public void VkLeaderboardIncludesOnlyVerifiedVkPlayers()
    {
        var store = CreateStore();
        var vkWinner = store.CreateVkSession("vk-user-1", "VK Winner");
        var vkLoser = store.CreateVkSession("vk-user-2", "VK Loser");
        store.RecordMatch("en", "vk-match", vkWinner.PlayerId, vkWinner.Name,
            vkLoser.PlayerId, vkLoser.Name, 0);
        store.RecordMatch("en", "guest-match", "guest-player", "Guest", vkLoser.PlayerId,
            vkLoser.Name, 0);

        var leaderboard = store.GetVkLeaderboard("en");
        Assert.Equal(2, leaderboard.Count);
        Assert.DoesNotContain(leaderboard, player => player.PlayerId == "guest-player");
        Assert.Equal(vkWinner.PlayerId, leaderboard[0].PlayerId);
        Assert.Equal(1, store.GetVkLeaderboardPosition("en", vkWinner.PlayerId)!.Value.Rank);
        Assert.Null(store.GetVkLeaderboardPosition("en", "guest-player"));
    }

    [Fact]
    public void VkAccountKeepsOneRatingAcrossIndependentSessionsAndRestarts()
    {
        var store = CreateStore();
        store.RecordMatch("en", "old-guest-match",
            "11111111111141118111111111111111", "Guest Alice",
            "22222222222242228222222222222222", "Opponent", 0);
        var phoneSession = store.CreateVkSession("vk-user-42", "Ivan Petrov",
            "11111111111141118111111111111111");
        var opponent = store.CreateVkSession("vk-opponent-7", "Opponent");
        store.RecordMatch("en", "cross-device-match", phoneSession.PlayerId, phoneSession.Name,
            opponent.PlayerId, opponent.Name, 0);

        var desktopSession = store.CreateVkSession("vk-user-42", "Ivan Petrov");
        Assert.Equal("11111111111141118111111111111111", phoneSession.PlayerId);
        Assert.Equal(phoneSession.PlayerId, desktopSession.PlayerId);
        Assert.True(store.IsLinkedPlayerId(phoneSession.PlayerId));
        Assert.False(store.IsLinkedPlayerId("33333333333343338333333333333333"));
        Assert.Equal(1500, desktopSession.Rating);
        Assert.Equal(1531, store.GetLeaderboard("en").Single(p => p.PlayerId == phoneSession.PlayerId).Rating);

        var reloaded = new RatingStore(database!);
        Assert.True(reloaded.TryResolveSessionToken(phoneSession.SessionToken, out var fromPhone));
        Assert.True(reloaded.TryResolveSessionToken(desktopSession.SessionToken, out var fromDesktop));
        Assert.Equal(fromPhone.PlayerId, fromDesktop.PlayerId);
        Assert.Equal(1500, fromPhone.Rating);
        Assert.Equal(1500, fromDesktop.Rating);
    }

    [Fact]
    public void MigrationDiscardsTestRatingsButPreservesVkIdentityAndSession()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            throw new Xunit.Sdk.SkipException("Set WORDFALL_TEST_POSTGRES to run PostgreSQL integration tests.");

        schema = "wordfall_migration_test_" + Guid.NewGuid().ToString("N");
        using (var admin = new NpgsqlConnection(ConnectionString))
        {
            admin.Open();
            using var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin);
            create.ExecuteNonQuery();
        }

        var builder = new NpgsqlConnectionStringBuilder(ConnectionString) { SearchPath = schema };
        database = new PostgresStateStore(builder.ConnectionString);
        database.InitializeAsync().GetAwaiter().GetResult();

        const string sessionToken = "existing-vk-session-token";
        var tokenHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sessionToken)));
        database.Save("ratings", new RatingStoreState
        {
            Players = new Dictionary<string, RatingEntry>
            {
                ["vk-player"] = new("vk-player", "VK Player", 1777, 42, 19, 3),
            },
            LanguagePlayers = new Dictionary<string, Dictionary<string, RatingEntry>>
            {
                ["en"] = new(StringComparer.Ordinal)
                {
                    ["vk-player"] = new("vk-player", "VK Player", 1777, 42, 19, 3),
                },
            },
            CompletedMatches = new HashSet<string> { "old-test-match" },
            VkAccounts = new Dictionary<string, string> { ["vk-user-1"] = "vk-player" },
            SessionTokens = new Dictionary<string, string> { [tokenHash] = "vk-player" },
        });

        var store = new RatingStore(database);
        Assert.True(store.TryResolveSessionToken(sessionToken, out var identity));
        Assert.Equal("vk-player", identity.PlayerId);
        Assert.True(store.IsLinkedPlayerId("vk-player"));
        Assert.Equal(1500, store.GetLeaderboard("en").Single().Rating);
        Assert.Equal(0, store.GetLeaderboard("en").Single().Wins);

        store.RecordMatch("en", "new-match", "vk-player", "VK Player", "opponent", "Opponent", 0);
        Assert.Equal(1516, store.GetLeaderboard("en").Single(p => p.PlayerId == "vk-player").Rating);

        var restarted = new RatingStore(database);
        Assert.True(restarted.TryResolveSessionToken(sessionToken, out _));
        Assert.Equal(1516, restarted.GetLeaderboard("en").Single(p => p.PlayerId == "vk-player").Rating);
    }

    [Fact]
    public void UnknownSessionTokenCannotResolveAnAccount()
    {
        var store = CreateStore();
        Assert.False(store.TryResolveSessionToken("not-a-session", out _));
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
