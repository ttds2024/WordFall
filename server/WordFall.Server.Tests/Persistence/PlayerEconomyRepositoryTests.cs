using Microsoft.EntityFrameworkCore;
using Npgsql;
using WordFall.Server.Persistence;

namespace WordFall.Server.Tests.Persistence;

public sealed class PlayerEconomyRepositoryTests : IAsyncLifetime
{
    private readonly string? connectionString = Environment.GetEnvironmentVariable("WORDFALL_TEST_POSTGRES");
    private string? schema;
    private WordFallDbContext? db;
    private PlayerEconomyRepository? repository;

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new Xunit.Sdk.SkipException("Set WORDFALL_TEST_POSTGRES to run PostgreSQL integration tests.");

        schema = "wordfall_orm_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(connectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema };
        var options = new DbContextOptionsBuilder<WordFallDbContext>().UseNpgsql(builder.ConnectionString).Options;
        db = new WordFallDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.RewardCatalog.Add(new RewardCatalogEntity {
            RewardKey = "ad_jokers_2", ItemKey = "joker", Quantity = 2,
            Source = "rewarded_ad", Enabled = true, DailyLimit = 10
        });
        await db.SaveChangesAsync();
        repository = new PlayerEconomyRepository(db);
    }

    [Fact]
    public async Task VerifiedRewardIsAtomicIdempotentAndSpendable()
    {
        Assert.True(await repository!.GrantVerifiedRewardAsync("test", "event-1", "vk-player", "ad_jokers_2"));
        Assert.False(await repository.GrantVerifiedRewardAsync("test", "event-1", "vk-player", "ad_jokers_2"));

        var inventory = await repository.GetInventoryAsync("vk-player");
        Assert.Equal(2, Assert.Single(inventory).Quantity);

        Assert.True(await repository.SpendItemAsync("vk-player", "joker", 1, "match-spend-1"));
        Assert.False(await repository.SpendItemAsync("vk-player", "joker", 1, "match-spend-1"));
        Assert.False(await repository.SpendItemAsync("vk-player", "joker", 2, "match-spend-2"));

        var remaining = await repository.GetInventoryAsync("vk-player");
        Assert.Equal(1, Assert.Single(remaining).Quantity);
        Assert.Equal(2, await db!.InventoryTransactions.CountAsync());
    }

    [Fact]
    public async Task SameProviderEventCannotCreditDifferentPlayersTwice()
    {
        Assert.True(await repository!.GrantVerifiedRewardAsync("test", "globally-unique-event", "vk-one", "ad_jokers_2"));
        Assert.False(await repository.GrantVerifiedRewardAsync("test", "globally-unique-event", "vk-two", "ad_jokers_2"));

        Assert.Equal(2, (await repository.GetInventoryAsync("vk-one")).Single().Quantity);
        Assert.Empty(await repository.GetInventoryAsync("vk-two"));
    }

    public async Task DisposeAsync()
    {
        if (db is not null) await db.DisposeAsync();
        if (schema is null || string.IsNullOrWhiteSpace(connectionString)) return;
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE", admin);
        await drop.ExecuteNonQueryAsync();
    }
}
