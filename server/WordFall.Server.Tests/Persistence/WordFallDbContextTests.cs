using Microsoft.EntityFrameworkCore;
using WordFall.Server.Persistence;

namespace WordFall.Server.Tests.Persistence;

public sealed class WordFallDbContextTests
{
    private static WordFallDbContext CreateContext() => new(new DbContextOptionsBuilder<WordFallDbContext>()
        .UseNpgsql("Host=localhost;Database=wordfall_model;Username=postgres;Password=postgres").Options);

    [Fact]
    public void MapsAllNormalizedEconomyTables()
    {
        using var db = CreateContext();
        var expected = new Dictionary<Type, string> {
            [typeof(PlayerEntity)] = "players", [typeof(PlayerIdentityEntity)] = "player_identities",
            [typeof(PlayerWalletEntity)] = "player_wallets", [typeof(PlayerInventoryEntity)] = "player_inventory",
            [typeof(RewardCatalogEntity)] = "reward_catalog", [typeof(AdRewardEventEntity)] = "ad_reward_events",
            [typeof(InventoryTransactionEntity)] = "inventory_transactions",
            [typeof(PaymentTransactionEntity)] = "payment_transactions",
            [typeof(PlatformPaymentEventEntity)] = "platform_payment_events"
        };
        foreach (var (type, table) in expected)
            Assert.Equal(table, db.Model.FindEntityType(type)!.GetTableName());
    }

    [Fact]
    public void InventoryAndIdempotencyHaveCompositeAndUniqueKeys()
    {
        using var db = CreateContext();
        var inventory = db.Model.FindEntityType(typeof(PlayerInventoryEntity))!;
        Assert.Equal(new[] { "PlayerId", "ItemKey" }, inventory.FindPrimaryKey()!.Properties.Select(x => x.Name));
        var ledger = db.Model.FindEntityType(typeof(InventoryTransactionEntity))!;
        Assert.Contains(ledger.GetIndexes(), x => x.IsUnique &&
            x.Properties.Select(p => p.Name).SequenceEqual(new[] { "PlayerId", "IdempotencyKey" }));
    }

    [Fact]
    public void ProviderIdentityIsUniquePerProviderSubject()
    {
        using var db = CreateContext();
        var identity = db.Model.FindEntityType(typeof(PlayerIdentityEntity))!;
        Assert.Contains(identity.GetIndexes(), x => x.IsUnique &&
            x.Properties.Select(p => p.Name).SequenceEqual(new[] { "Provider", "ProviderSubjectHash" }));
    }
}
