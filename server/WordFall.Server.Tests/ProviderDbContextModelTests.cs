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
    [InlineData("vk")]
    [InlineData("yandex")]
    [InlineData("guest")]
    public void ProviderFactoryRequiresDedicatedConnectionString(string provider)
    {
        var configuration = new ConfigurationBuilder().Build();
        var factory = new ProviderDbContextFactory(configuration);

        Assert.Throws<InvalidOperationException>(() => factory.Create(provider));
    }
}
