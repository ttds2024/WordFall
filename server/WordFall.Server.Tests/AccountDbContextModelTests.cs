using Microsoft.EntityFrameworkCore;
using WordFall.Server.Persistence;
namespace WordFall.Server.Tests;
public sealed class AccountDbContextModelTests
{
    private static AccountDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AccountDbContext>()
            .UseNpgsql("Host=localhost;Database=wordfall_accounts_model_test;Username=test;Password=test")
            .Options);

    [Fact]
    public void PlayerLinkUsesProviderAndPlayerAsCompositeKey()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(AccountPlayerLinkEntity))!;
        Assert.Equal(new[] { nameof(AccountPlayerLinkEntity.Provider), nameof(AccountPlayerLinkEntity.PlayerId) },
            entity.FindPrimaryKey()!.Properties.Select(x => x.Name));
    }

    [Fact]
    public void AccountPlayerLinkReferencesCentralAccount()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(AccountPlayerLinkEntity))!;
        var foreignKey = entity.GetForeignKeys().Single();
        Assert.Equal(nameof(AccountPlayerLinkEntity.AccountId), foreignKey.Properties.Single().Name);
        Assert.Equal(typeof(WordFallAccountEntity), foreignKey.PrincipalEntityType.ClrType);
    }
}