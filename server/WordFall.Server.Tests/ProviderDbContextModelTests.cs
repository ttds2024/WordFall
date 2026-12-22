using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using WordFall.Server.Persistence;

namespace WordFall.Server.Tests;

public sealed class ProviderDbContextModelTests
{
    private static ProviderDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ProviderDbContext>()
            .UseNpgsql("Host=localhost;Database=wordfall_model_test;Username=test;Password=test")
            .Options);

    private static IConfiguration CreateProviderConfiguration(bool shared = false) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:WordFallVk"] = "Host=postgres;Database=wordfall_vk;Username=test;Password=test",
            ["ConnectionStrings:WordFallYandex"] = shared
                ? "Host=postgres;Database=wordfall_vk;Username=test;Password=test"
                : "Host=postgres;Database=wordfall_yandex;Username=test;Password=test",
            ["ConnectionStrings:WordFallGuest"] = "Host=postgres;Database=wordfall_guest;Username=test;Password=test"
        }).Build();

    [Fact]
    public void RatingsAreUniquePerPlayerAndLanguage()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(PlayerRatingEntity))!;
        var primaryKey = entity.FindPrimaryKey()!;

        Assert.Equal(
            new[] { nameof(PlayerRatingEntity.PlayerId), nameof(PlayerRatingEntity.Language) },
            primaryKey.Properties.Select(property => property.Name));
    }

    [Fact]
    public void PlayerProfileAvatarIsOptionalAndStoredOnThePlayer()
    {
        using var context = CreateContext();
        var player = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PlayerEntity))!;
        var avatar = player.FindProperty(nameof(PlayerEntity.AvatarUrl))!;

        Assert.True(avatar.IsNullable);
        Assert.Equal(2048, avatar.GetMaxLength());
        Assert.Equal("avatar_url", avatar.GetColumnName(StoreObjectIdentifier.Table("players", null)));
    }

    [Fact]
    public void ExternalIdentitySubjectIsUniqueWithinOneProviderDatabase()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(ExternalIdentityEntity))!;
        var index = entity.GetIndexes().Single(x =>
            x.Properties.Single().Name == nameof(ExternalIdentityEntity.ProviderSubjectHash));

        Assert.True(index.IsUnique);
    }

    [Theory]
    [InlineData("vk", "wordfall_vk")]
    [InlineData("yandex", "wordfall_yandex")]
    [InlineData("guest", "wordfall_guest")]
    public void ProviderFactorySelectsItsOwnDatabase(string provider, string expectedDatabase)
    {
        var factory = new ProviderDbContextFactory(CreateProviderConfiguration());
        using var context = factory.Create(provider);

        Assert.Equal(expectedDatabase, context.Database.GetDbConnection().Database);
    }

    [Fact]
    public void InventoryIsKeyedByProviderLocalPlayerAndItem()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(PlayerInventoryEntity))!;
        var primaryKey = entity.FindPrimaryKey()!;

        Assert.Equal(
            new[] { nameof(PlayerInventoryEntity.PlayerId), nameof(PlayerInventoryEntity.ItemKey) },
            primaryKey.Properties.Select(property => property.Name));
    }

    [Fact]
    public void WalletIsOneToOneWithProviderLocalPlayer()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(PlayerWalletEntity))!;
        var foreignKey = entity.GetForeignKeys().Single();

        Assert.True(foreignKey.IsUnique);
        Assert.Equal(nameof(PlayerWalletEntity.PlayerId), foreignKey.Properties.Single().Name);
    }

    [Fact]
    public void InventoryLedgerHasUniquePlayerIdempotencyIndex()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(InventoryTransactionEntity))!;
        var index = entity.GetIndexes().Single(x =>
            x.Properties.Select(p => p.Name).SequenceEqual(new[]
            {
                nameof(InventoryTransactionEntity.PlayerId),
                nameof(InventoryTransactionEntity.IdempotencyKey)
            }));

        Assert.True(index.IsUnique);
    }

    [Fact]
    public void GemsWalletAndLedgerAreProviderLocalAndIdempotent()
    {
        using var context = CreateContext();
        var wallet = context.Model.FindEntityType(typeof(GemWalletEntity))!;
        var walletForeignKey = wallet.GetForeignKeys().Single();
        Assert.Equal(nameof(GemWalletEntity.PlayerId), walletForeignKey.Properties.Single().Name);
        Assert.True(walletForeignKey.IsUnique);

        var model = context.GetService<IDesignTimeModel>().Model;
        var ledger = model.FindEntityType(typeof(GemLedgerEntity))!;
        var idempotencyIndex = ledger.GetIndexes().Single(x =>
            x.Properties.Select(p => p.Name).SequenceEqual(new[]
            {
                nameof(GemLedgerEntity.PlayerId),
                nameof(GemLedgerEntity.IdempotencyKey)
            }));
        Assert.True(idempotencyIndex.IsUnique);
        Assert.Contains(ledger.GetCheckConstraints(), x =>
            x.Name == "ck_gem_ledger_delta" && x.Sql == "delta <> 0");
    }

    [Fact]
    public void GemsWalletEnforcesSingleNonNegativeBalance()
    {
        using var context = CreateContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        var wallet = model.FindEntityType(typeof(GemWalletEntity))!;
        var constraints = wallet.GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);

        Assert.Equal("balance >= 0", constraints["ck_gem_wallets_balance"]);
        Assert.Single(constraints);
    }

    [Fact]
    public void ProviderFactoryRejectsSharedDatabaseTargets()
    {
        var factory = new ProviderDbContextFactory(CreateProviderConfiguration(shared: true));

        Assert.Throws<InvalidOperationException>(() => factory.Create("vk"));
    }

    [Fact]
    public void ProviderFactoryRequiresAllThreeDedicatedConnectionStrings()
    {
        var factory = new ProviderDbContextFactory(new ConfigurationBuilder().Build());

        Assert.Throws<InvalidOperationException>(() => factory.Create("guest"));
    }
}
