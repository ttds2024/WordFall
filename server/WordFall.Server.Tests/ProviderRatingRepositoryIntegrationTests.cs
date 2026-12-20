using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using WordFall.Server.Auth;
using WordFall.Server.Persistence;

namespace WordFall.Server.Tests;

public sealed class ProviderRatingRepositoryIntegrationTests
{
    [Fact]
    public async Task ConcurrentOverlappingMatchesSerializePerPlayerAndRemainIdempotent()
    {
        var adminConnectionString = Environment.GetEnvironmentVariable("WORDFALL_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(adminConnectionString)) return;

        var suffix = Guid.NewGuid().ToString("N");
        var databaseName = $"wordfall_ratings_{suffix}";
        var adminBuilder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = "postgres" };
        var targetBuilder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = databaseName };

        await using (var admin = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:WordFallGuest"] = targetBuilder.ConnectionString
            }).Build();

            var databases = new ProviderDbContextFactory(configuration);
            await using (var schema = databases.Create(PlayerProviders.Guest))
                await schema.Database.MigrateAsync();

            var now = DateTimeOffset.UtcNow;
            var playerIds = Enumerable.Range(0, 25).Select(index => $"rating-player-{index:D3}").ToArray();
            await using (var seed = databases.Create(PlayerProviders.Guest))
            {
                seed.Players.AddRange(playerIds.Select((id, index) => new PlayerEntity
                {
                    PlayerId = id,
                    DisplayName = $"Player {index}",
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                }));
                await seed.SaveChangesAsync();
            }

            var repository = new ProviderRatingRepository(databases);
            const int concurrentMatches = 20;

            // Every match shares player 000. Alternate seat order so the repository must
            // acquire the same two player locks in deterministic order regardless of seats.
            var overlapping = await Task.WhenAll(Enumerable.Range(0, concurrentMatches).Select(index =>
                index % 2 == 0
                    ? repository.RecordMatchAsync(
                        PlayerProviders.Guest, "en", $"overlap-{index:D3}",
                        playerIds[0], "Shared", playerIds[index + 1], $"Opponent {index}", 0)
                    : repository.RecordMatchAsync(
                        PlayerProviders.Guest, "en", $"overlap-{index:D3}",
                        playerIds[index + 1], $"Opponent {index}", playerIds[0], "Shared", 1)));

            Assert.Equal(concurrentMatches, overlapping.Length);
            await using (var verify = databases.Create(PlayerProviders.Guest))
            {
                Assert.Equal(concurrentMatches, await verify.CompletedMatches.CountAsync());

                var shared = await verify.PlayerRatings.SingleAsync(
                    rating => rating.PlayerId == playerIds[0] && rating.Language == "en");
                Assert.Equal(concurrentMatches, shared.Wins);
                Assert.Equal(0, shared.Losses);
                Assert.Equal(0, shared.Draws);

                var opponents = await verify.PlayerRatings
                    .Where(rating => rating.PlayerId != playerIds[0] && rating.Language == "en")
                    .ToListAsync();
                Assert.Equal(concurrentMatches, opponents.Count);
                Assert.All(opponents, opponent =>
                {
                    Assert.Equal(0, opponent.Wins);
                    Assert.Equal(1, opponent.Losses);
                    Assert.Equal(0, opponent.Draws);
                    Assert.True(opponent.Rating < 1500);
                });

                // Elo is zero-sum; all committed rating changes must balance exactly.
                Assert.Equal(1500L * (concurrentMatches + 1),
                    (long)shared.Rating + opponents.Sum(x => (long)x.Rating));
            }

            // Reversed seat order on the same pair must not deadlock because lock ordering
            // is based on PlayerId, not on who was passed as first/second.
            await Task.WhenAll(
                repository.RecordMatchAsync(
                    PlayerProviders.Guest, "en", "reversed-order-a",
                    playerIds[21], "A", playerIds[22], "B", 0),
                repository.RecordMatchAsync(
                    PlayerProviders.Guest, "en", "reversed-order-b",
                    playerIds[22], "B", playerIds[21], "A", 0));

            // Concurrent duplicate completion calls must award the Elo result exactly once.
            var duplicateResults = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
                repository.RecordMatchAsync(
                    PlayerProviders.Guest, "en", "duplicate-match",
                    playerIds[23], "Duplicate A", playerIds[24], "Duplicate B", 0)));

            Assert.Single(duplicateResults.Where(result => result.FirstDelta != 0));
            await using (var verify = databases.Create(PlayerProviders.Guest))
            {
                Assert.Equal(23, await verify.CompletedMatches.CountAsync());

                var first = await verify.PlayerRatings.SingleAsync(
                    rating => rating.PlayerId == playerIds[23] && rating.Language == "en");
                var second = await verify.PlayerRatings.SingleAsync(
                    rating => rating.PlayerId == playerIds[24] && rating.Language == "en");
                Assert.Equal(1, first.Wins);
                Assert.Equal(1, second.Losses);
                Assert.Equal(0, first.Losses);
                Assert.Equal(0, second.Wins);
            }
        }
        finally
        {
            await using var admin = new NpgsqlConnection(adminBuilder.ConnectionString);
            await admin.OpenAsync();
            await using (var terminate = new NpgsqlCommand(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @database AND pid <> pg_backend_pid()",
                admin))
            {
                terminate.Parameters.AddWithValue("database", databaseName);
                await terminate.ExecuteNonQueryAsync();
            }
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\"", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
