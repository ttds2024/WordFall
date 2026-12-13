using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using WordFall.Server.Auth;
using WordFall.Server.Persistence;

namespace WordFall.Server.Tests;

public sealed class LegacyVkImportIntegrationTests
{
    [Fact]
    public async Task ImportsLegacyVkIdentityRatingAndEconomyIdempotently()
    {
        var adminConnectionString = Environment.GetEnvironmentVariable("WORDFALL_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(adminConnectionString)) return;

        var suffix = Guid.NewGuid().ToString("N");
        var sourceDatabase = $"wordfall_legacy_{suffix}";
        var targetDatabase = $"wordfall_vk_{suffix}";
        var yandexDatabase = $"wordfall_yandex_{suffix}";
        var guestDatabase = $"wordfall_guest_{suffix}";
        var adminBuilder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = "postgres" };
        var sourceBuilder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = sourceDatabase };
        var targetBuilder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = targetDatabase };
        var yandexBuilder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = yandexDatabase };
        var guestBuilder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = guestDatabase };
        var dailyPath = Path.Combine(Path.GetTempPath(), $"wordfall-daily-{suffix}.json");

        await using (var admin = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await admin.OpenAsync();
            await ExecuteAsync(admin, $"CREATE DATABASE \"{sourceDatabase}\"");
            await ExecuteAsync(admin, $"CREATE DATABASE \"{targetDatabase}\"");
            await ExecuteAsync(admin, $"CREATE DATABASE \"{yandexDatabase}\"");
            await ExecuteAsync(admin, $"CREATE DATABASE \"{guestDatabase}\"");
        }

        try
        {
            await CreateLegacySourceAsync(sourceBuilder.ConnectionString);
            var options = new DbContextOptionsBuilder<ProviderDbContext>()
                .UseNpgsql(targetBuilder.ConnectionString).Options;
            await using (var target = new ProviderDbContext(options))
            {
                var snapshot = target.GetService<IMigrationsAssembly>().ModelSnapshot
                    ?? throw new InvalidOperationException("ProviderDbContext model snapshot is missing.");
                var snapshotModel = target.GetService<IModelRuntimeInitializer>()
                    .Initialize(snapshot.Model, designTime: true);
                var operations = target.GetService<IMigrationsModelDiffer>().GetDifferences(
                    snapshotModel.GetRelationalModel(), target.GetService<IDesignTimeModel>().Model.GetRelationalModel());
                var descriptions = operations.Select(operation => operation switch
                {
                    AlterColumnOperation alter =>
                        $"AlterColumn {alter.Table}.{alter.Name}: type={alter.ColumnType}, oldType={alter.OldColumn.ColumnType}, nullable={alter.IsNullable}, oldNullable={alter.OldColumn.IsNullable}, clr={alter.ClrType.Name}, oldClr={alter.OldColumn.ClrType.Name}",
                    CreateIndexOperation index =>
                        $"CreateIndex {index.Table}.{index.Name} ({string.Join(",", index.Columns)}), unique={index.IsUnique}",
                    _ => operation.GetType().Name
                });
                Assert.True(operations.Count == 0,
                    "ProviderDbContext snapshot differs from the runtime model: " +
                    string.Join(" | ", descriptions));
                await target.Database.MigrateAsync();
            }

            var identityImport = await LegacyVkIdentityImporter.ImportAsync(
                sourceBuilder.ConnectionString, targetBuilder.ConnectionString);
            Assert.Equal(1, identityImport.MappingsFound);
            Assert.Equal(1, identityImport.PlayersCreated);
            Assert.Equal(1, identityImport.MappingsCreated);
            Assert.Equal(1, identityImport.RatingsCreated);

            await File.WriteAllTextAsync(dailyPath, """
                {
                  "best": {
                    "2026-01-02:en:11111111111141118111111111111111": {
                      "playerId": "11111111111141118111111111111111",
                      "name": "VK Test Player", "score": 900, "language": "en", "date": "2026-01-02"
                    },
                    "2026-01-02:ru:99999999999949998999999999999999": {
                      "playerId": "99999999999949998999999999999999",
                      "name": "Unmapped Guest", "score": 700, "language": "ru", "date": "2026-01-02"
                    }
                  }
                }
                """);
            var dailyImport = await LegacyVkDailyChallengeImporter.ImportAsync(
                dailyPath, targetBuilder.ConnectionString);
            Assert.Equal(1, dailyImport.ScoresImported);
            Assert.Equal(0, dailyImport.ScoresAlreadyPresent);
            Assert.Equal(1, dailyImport.UnmappedPlayersSkipped);

            var repeatedDailyImport = await LegacyVkDailyChallengeImporter.ImportAsync(
                dailyPath, targetBuilder.ConnectionString);
            Assert.Equal(0, repeatedDailyImport.ScoresImported);
            Assert.Equal(1, repeatedDailyImport.ScoresAlreadyPresent);
            Assert.Equal(1, repeatedDailyImport.UnmappedPlayersSkipped);

            var economyImport = await LegacyVkEconomyImporter.ImportAsync(
                sourceBuilder.ConnectionString, targetBuilder.ConnectionString);
            Assert.Equal(1, economyImport.WalletsImported);
            Assert.Equal(1, economyImport.InventoryItemsImported);
            Assert.Equal(0, economyImport.RewardCatalogRowsImported);
            Assert.Equal(1, economyImport.AdRewardEventsImported);
            Assert.Equal(1, economyImport.InventoryTransactionsImported);
            Assert.Equal(1, economyImport.PaymentsImported);
            Assert.Equal(1, economyImport.PaymentEventsImported);

            const string playerId = "11111111111141118111111111111111";
            await using (var target = new ProviderDbContext(options))
            {
                var player = await target.Players.SingleAsync(x => x.PlayerId == playerId);
                Assert.Equal("VK Test Player", player.DisplayName);

                var subjectHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("vk-subject-42")));
                Assert.Equal(playerId, (await target.ExternalIdentities.SingleAsync(
                    x => x.ProviderSubjectHash == subjectHash)).PlayerId);

                var rating = await target.PlayerRatings.SingleAsync(x => x.PlayerId == playerId && x.Language == "en");
                Assert.Equal(1642, rating.Rating);
                Assert.Equal(4, rating.Wins);
                Assert.Equal(1, rating.Losses);
                Assert.Equal(2, rating.Draws);

                var wallet = await target.PlayerWallets.SingleAsync(x => x.PlayerId == playerId);
                Assert.Equal("COIN", wallet.CurrencyCode);
                Assert.Equal(1234, wallet.Balance);
                Assert.Equal(9, (await target.PlayerInventory.SingleAsync(
                    x => x.PlayerId == playerId && x.ItemKey == "joker")).Quantity);

                Assert.Single(await target.DailyChallengeScores.ToListAsync());
                Assert.Single(await target.AdRewardEvents.ToListAsync());
                Assert.Single(await target.InventoryTransactions.ToListAsync());
                Assert.Equal(42, (await target.PaymentTransactions.SingleAsync()).PaymentId);
                Assert.Single(await target.PlatformPaymentEvents.ToListAsync());
            }

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:WordFallVk"] = targetBuilder.ConnectionString,
                ["ConnectionStrings:WordFallYandex"] = yandexBuilder.ConnectionString,
                ["ConnectionStrings:WordFallGuest"] = guestBuilder.ConnectionString,
                ["Authentication:Jwt:Issuer"] = "wordfall-tests",
                ["Authentication:Jwt:Audience"] = "wordfall-tests-client",
                ["Authentication:Jwt:SigningKey"] = "a-test-signing-key-with-at-least-32-bytes",
                ["Authentication:Jwt:AccessTokenMinutes"] = "15",
                ["Economy:VkStarterPack:Gems"] = "500",
                ["Economy:VkStarterPack:Jokers"] = "100",
                ["Economy:VkStarterPack:Shields"] = "100"
            }).Build();
            var tokenService = new PlayerTokenService(configuration);
            var authService = new PlayerAuthService(new ProviderDbContextFactory(configuration), tokenService, configuration);

            await using (var yandex = new ProviderDbContext(
                new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(yandexBuilder.ConnectionString).Options))
                await yandex.Database.MigrateAsync();
            await using (var guest = new ProviderDbContext(
                new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(guestBuilder.ConnectionString).Options))
                await guest.Database.MigrateAsync();

            // The same external subject in another provider is a separate account and database row.
            var yandexResult = await authService.AuthenticateExternalAsync(
                PlayerProviders.Yandex, "vk-subject-42", "Yandex Test Player", CancellationToken.None);
            Assert.NotEqual(playerId, yandexResult.PlayerId);
            var guestResult = await authService.CreateGuestAsync("Guest Test Player", CancellationToken.None);
            Assert.NotEqual(playerId, guestResult.PlayerId);
            Assert.NotEqual(yandexResult.PlayerId, guestResult.PlayerId);

            await using (var yandex = new ProviderDbContext(
                new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(yandexBuilder.ConnectionString).Options))
            {
                Assert.Single(await yandex.Players.ToListAsync());
                Assert.Single(await yandex.ExternalIdentities.ToListAsync());
                Assert.Empty(await yandex.PlayerRatings.ToListAsync());
            }
            await using (var guest = new ProviderDbContext(
                new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(guestBuilder.ConnectionString).Options))
            {
                Assert.Single(await guest.Players.ToListAsync());
                Assert.Empty(await guest.ExternalIdentities.ToListAsync());
            }

            var authResult = await authService.AuthenticateExternalAsync(
                PlayerProviders.Vk, "vk-subject-42", "VK Test Player", CancellationToken.None);
            Assert.Equal(playerId, authResult.PlayerId);
            Assert.True(tokenService.TryValidate(authResult.AccessToken, out var principal));
            Assert.True(tokenService.TryReadIdentity(principal, out var provider, out var tokenPlayerId));
            Assert.Equal(PlayerProviders.Vk, provider);
            Assert.Equal(playerId, tokenPlayerId);

            // Simulate a pre-Gems VK session whose starter pack was never backfilled.
            // Refresh must grant it exactly once and must not overwrite an existing balance.
            await using (var target = new ProviderDbContext(
                new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(targetBuilder.ConnectionString).Options))
            {
                target.GemLedger.RemoveRange(await target.GemLedger
                    .Where(x => x.PlayerId == playerId && x.IdempotencyKey == "starter:gems").ToListAsync());
                target.GemWallets.RemoveRange(await target.GemWallets
                    .Where(x => x.PlayerId == playerId).ToListAsync());
                await target.SaveChangesAsync();
            }

            var refreshed = await authService.RefreshAsync(
                PlayerProviders.Vk, authResult.RefreshToken, CancellationToken.None);
            Assert.NotNull(refreshed);
            Assert.Equal(playerId, refreshed.PlayerId);
            await using (var target = new ProviderDbContext(
                new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(targetBuilder.ConnectionString).Options))
            {
                Assert.Equal(500, (await target.GemWallets.SingleAsync(x => x.PlayerId == playerId)).Balance);
                Assert.Equal(500, await target.GemLedger.Where(
                    x => x.PlayerId == playerId && x.IdempotencyKey == "starter:gems").SumAsync(x => x.Delta));
            }
            Assert.NotEqual(authResult.RefreshToken, refreshed.RefreshToken);
            Assert.Null(await authService.RefreshAsync(
                PlayerProviders.Vk, authResult.RefreshToken, CancellationToken.None));

            var repeatedIdentityImport = await LegacyVkIdentityImporter.ImportAsync(
                sourceBuilder.ConnectionString, targetBuilder.ConnectionString);
            var repeatedEconomyImport = await LegacyVkEconomyImporter.ImportAsync(
                sourceBuilder.ConnectionString, targetBuilder.ConnectionString);
            Assert.Equal(0, repeatedIdentityImport.PlayersCreated);
            Assert.Equal(0, repeatedIdentityImport.MappingsCreated);
            Assert.Equal(0, repeatedIdentityImport.RatingsCreated);
            Assert.Equal(0, repeatedEconomyImport.WalletsImported);
            Assert.Equal(0, repeatedEconomyImport.InventoryItemsImported);
            Assert.Equal(0, repeatedEconomyImport.AdRewardEventsImported);
            Assert.Equal(0, repeatedEconomyImport.InventoryTransactionsImported);
            Assert.Equal(0, repeatedEconomyImport.PaymentsImported);
            Assert.Equal(0, repeatedEconomyImport.PaymentEventsImported);
        }
        finally
        {
            if (File.Exists(dailyPath)) File.Delete(dailyPath);
            await using var admin = new NpgsqlConnection(adminBuilder.ConnectionString);
            await admin.OpenAsync();
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{guestDatabase}\" WITH (FORCE)");
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{yandexDatabase}\" WITH (FORCE)");
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{targetDatabase}\" WITH (FORCE)");
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{sourceDatabase}\" WITH (FORCE)");
        }
    }

    private static async Task CreateLegacySourceAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await ExecuteAsync(connection, """
            CREATE TABLE wordfall_state (state_key text PRIMARY KEY, payload jsonb NOT NULL);
            CREATE TABLE players (player_id text PRIMARY KEY, created_at timestamptz NOT NULL DEFAULT now());
            CREATE TABLE player_wallets (
                player_id text PRIMARY KEY REFERENCES players(player_id), currency_code text NOT NULL,
                balance bigint NOT NULL CHECK (balance >= 0), updated_at timestamptz NOT NULL DEFAULT now());
            CREATE TABLE player_inventory (
                player_id text NOT NULL REFERENCES players(player_id), item_key text NOT NULL,
                quantity bigint NOT NULL CHECK (quantity >= 0), updated_at timestamptz NOT NULL DEFAULT now(),
                PRIMARY KEY(player_id, item_key));
            CREATE TABLE reward_catalog (
                reward_key text PRIMARY KEY, item_key text NOT NULL, quantity integer NOT NULL,
                source text NOT NULL, enabled boolean NOT NULL DEFAULT true, daily_limit integer);
            CREATE TABLE ad_reward_events (
                event_id bigserial PRIMARY KEY, provider text NOT NULL, provider_event_id text NOT NULL,
                player_id text NOT NULL REFERENCES players(player_id),
                reward_key text NOT NULL REFERENCES reward_catalog(reward_key), item_key text NOT NULL,
                quantity integer NOT NULL, verified_at timestamptz NOT NULL DEFAULT now(),
                UNIQUE(provider, provider_event_id));
            CREATE TABLE inventory_transactions (
                transaction_id bigserial PRIMARY KEY, player_id text NOT NULL REFERENCES players(player_id),
                item_key text NOT NULL, quantity_delta bigint NOT NULL, reason text NOT NULL,
                idempotency_key text NOT NULL, metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
                created_at timestamptz NOT NULL DEFAULT now(), UNIQUE(player_id, idempotency_key));
            CREATE TABLE payment_transactions (
                payment_id bigserial PRIMARY KEY, player_id text NOT NULL REFERENCES players(player_id),
                provider text NOT NULL, provider_payment_id text NOT NULL, product_key text NOT NULL,
                status text NOT NULL, created_at timestamptz NOT NULL DEFAULT now(), verified_at timestamptz,
                UNIQUE(provider, provider_payment_id));
            CREATE TABLE platform_payment_events (
                event_id bigserial PRIMARY KEY, provider text NOT NULL, provider_event_id text NOT NULL,
                payment_id bigint NOT NULL REFERENCES payment_transactions(payment_id),
                payload_hash bytea NOT NULL, received_at timestamptz NOT NULL DEFAULT now(),
                UNIQUE(provider, provider_event_id));
            """);

        const string playerId = "11111111111141118111111111111111";
        const string payload = """
            {
              "players": {
                "11111111111141118111111111111111": {
                  "playerId": "11111111111141118111111111111111",
                  "name": "VK Test Player", "rating": 1500, "wins": 0, "losses": 0, "draws": 0
                }
              },
              "languagePlayers": {
                "en": {
                  "11111111111141118111111111111111": {
                    "playerId": "11111111111141118111111111111111",
                    "name": "VK Test Player", "rating": 1642, "wins": 4, "losses": 1, "draws": 2
                  }
                }
              },
              "vkAccounts": { "vk-subject-42": "11111111111141118111111111111111" },
              "completedMatches": [], "sessionTokens": {}
            }
            """;
        await using (var state = new NpgsqlCommand(
            "INSERT INTO wordfall_state(state_key, payload) VALUES ('ratings-v2', @payload)", connection))
        {
            state.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, payload);
            await state.ExecuteNonQueryAsync();
        }

        await using (var player = new NpgsqlCommand(
            "INSERT INTO players(player_id) VALUES (@player)", connection))
        {
            player.Parameters.AddWithValue("player", playerId);
            await player.ExecuteNonQueryAsync();
        }
        await ExecuteAsync(connection, """
            INSERT INTO reward_catalog(reward_key, item_key, quantity, source, enabled, daily_limit) VALUES
                ('ad_jokers_2', 'joker', 2, 'rewarded_ad', true, 10),
                ('ad_shield_1', 'shield', 1, 'rewarded_ad', true, 10),
                ('ad_anti_bad_1', 'anti_bad', 1, 'rewarded_ad', true, 10)
            """);
        foreach (var statement in new[]
        {
            "INSERT INTO player_wallets(player_id, currency_code, balance) VALUES (@player, 'COIN', 1234)",
            "INSERT INTO player_inventory(player_id, item_key, quantity) VALUES (@player, 'joker', 9)",
            "INSERT INTO ad_reward_events(provider, provider_event_id, player_id, reward_key, item_key, quantity) VALUES ('admob', 'ad-event-1', @player, 'ad_jokers_2', 'joker', 2)",
            "INSERT INTO inventory_transactions(player_id, item_key, quantity_delta, reason, idempotency_key, metadata) VALUES (@player, 'joker', 2, 'rewarded_ad', 'admob:ad-event-1', '{}'::jsonb)",
            "INSERT INTO payment_transactions(payment_id, player_id, provider, provider_payment_id, product_key, status) VALUES (42, @player, 'vk', 'payment-42', 'starter-pack', 'verified')",
            "INSERT INTO platform_payment_events(provider, provider_event_id, payment_id, payload_hash) VALUES ('vk', 'platform-event-42', 42, decode('aabbcc', 'hex'))"
        })
        {
            await using var command = new NpgsqlCommand(statement, connection);
            command.Parameters.AddWithValue("player", playerId);
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
