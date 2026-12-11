using Microsoft.EntityFrameworkCore;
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
