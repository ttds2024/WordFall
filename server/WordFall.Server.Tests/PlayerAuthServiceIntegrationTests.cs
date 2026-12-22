using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using WordFall.Server.Auth;
using WordFall.Server.Persistence;

namespace WordFall.Server.Tests;

public sealed class PlayerAuthServiceIntegrationTests
{
    [Fact]
    public async Task ConcurrentFirstLoginForSameVkIdentityCreatesOnePlayerAndOneStarterPack()
    {
        var adminConnectionString = Environment.GetEnvironmentVariable("WORDFALL_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(adminConnectionString)) return;

        var suffix = Guid.NewGuid().ToString("N");
        var databaseName = $"wordfall_auth_{suffix}";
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
                ["ConnectionStrings:WordFallVk"] = targetBuilder.ConnectionString,
                ["Authentication:Jwt:Issuer"] = "wordfall-auth-tests",
                ["Authentication:Jwt:Audience"] = "wordfall-auth-tests-client",
                ["Authentication:Jwt:SigningKey"] = "a-test-signing-key-with-at-least-32-bytes",
                ["Authentication:Jwt:AccessTokenMinutes"] = "15",
                ["Economy:VkStarterPack:Gems"] = "500",
                ["Economy:VkStarterPack:Jokers"] = "100",
                ["Economy:VkStarterPack:Shields"] = "100"
            }).Build();

            var databases = new ProviderDbContextFactory(configuration);
            await using (var schema = databases.Create(PlayerProviders.Vk))
                await schema.Database.MigrateAsync();

            var auth = new PlayerAuthService(databases, new PlayerTokenService(configuration), configuration);
            const int concurrentLogins = 12;
            const string avatarUrl = "https://sun9-1.userapi.com/profile/test.jpg";
            var results = await Task.WhenAll(Enumerable.Range(0, concurrentLogins).Select(index =>
                auth.AuthenticateExternalAsync(
                    PlayerProviders.Vk, "same-vk-subject", $"Player {index}", CancellationToken.None, avatarUrl)));

            Assert.Single(results.Select(result => result.PlayerId).Distinct());
            Assert.Equal(concurrentLogins, results.Select(result => result.RefreshToken).Distinct().Count());

            await using var verify = databases.Create(PlayerProviders.Vk);
            Assert.Equal(1, await verify.Players.CountAsync());
            var persistedPlayer = await verify.Players.SingleAsync();
            Assert.Equal(avatarUrl, persistedPlayer.AvatarUrl);
            Assert.False(await auth.UpdateAvatarAsync(
                PlayerProviders.Vk, persistedPlayer.PlayerId, "https://untrusted.example/avatar.jpg"));
            await verify.Entry(persistedPlayer).ReloadAsync();
            Assert.Equal(avatarUrl, persistedPlayer.AvatarUrl);
            Assert.Equal(1, await verify.ExternalIdentities.CountAsync());
            Assert.Equal(concurrentLogins, await verify.PlayerSessions.CountAsync());
            Assert.Equal(1, await verify.GemWallets.CountAsync());
            Assert.Equal(500L, await verify.GemWallets.Select(x => x.Balance).SingleAsync());
            Assert.Equal(1, await verify.GemLedger.CountAsync());

            var inventory = await verify.PlayerInventory.OrderBy(x => x.ItemKey).ToListAsync();
            Assert.Collection(inventory,
                item => { Assert.Equal("joker", item.ItemKey); Assert.Equal(100L, item.Quantity); },
                item => { Assert.Equal("shield", item.ItemKey); Assert.Equal(100, item.Quantity); });
            Assert.Equal(2, await verify.InventoryTransactions.CountAsync());

            // Rotating the same refresh token concurrently must have a single winner.
            var refreshToken = results[0].RefreshToken;
            var refreshResults = await Task.WhenAll(
                auth.RefreshAsync(PlayerProviders.Vk, refreshToken, CancellationToken.None),
                auth.RefreshAsync(PlayerProviders.Vk, refreshToken, CancellationToken.None));
            Assert.Single(refreshResults.Where(result => result is not null));

            var oldSession = await verify.PlayerSessions.SingleAsync(
                session => session.TokenHash == Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken))));
            Assert.NotNull(oldSession.RevokedAtUtc);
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

    [Fact]
    public async Task GuestLoginPersistsPlayerAndRefreshSessionAtomically()
    {
        var adminConnectionString = Environment.GetEnvironmentVariable("WORDFALL_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(adminConnectionString)) return;

        var suffix = Guid.NewGuid().ToString("N");
        var databaseName = $"wordfall_guest_auth_{suffix}";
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
                ["ConnectionStrings:WordFallGuest"] = targetBuilder.ConnectionString,
                ["Authentication:Jwt:Issuer"] = "wordfall-auth-tests",
                ["Authentication:Jwt:Audience"] = "wordfall-auth-tests-client",
                ["Authentication:Jwt:SigningKey"] = "a-test-signing-key-with-at-least-32-bytes",
                ["Authentication:Jwt:AccessTokenMinutes"] = "15"
            }).Build();

            var databases = new ProviderDbContextFactory(configuration);
            await using (var schema = databases.Create(PlayerProviders.Guest))
                await schema.Database.MigrateAsync();

            var auth = new PlayerAuthService(databases, new PlayerTokenService(configuration), configuration);
            var result = await auth.CreateGuestAsync("Guest", CancellationToken.None);

            await using var verify = databases.Create(PlayerProviders.Guest);
            Assert.Equal(1, await verify.Players.CountAsync());
            Assert.Equal(1, await verify.PlayerSessions.CountAsync());
            var session = await verify.PlayerSessions.SingleAsync();
            var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(result.RefreshToken)));
            Assert.Equal(tokenHash, session.TokenHash);
            Assert.Equal(result.PlayerId, session.PlayerId);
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
