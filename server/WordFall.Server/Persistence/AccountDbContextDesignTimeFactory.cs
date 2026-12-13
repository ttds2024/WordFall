using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
namespace WordFall.Server.Persistence;
public sealed class AccountDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AccountDbContext>
{
    public AccountDbContext CreateDbContext(string[] args)
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__WordFallAccounts");
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("Set ConnectionStrings__WordFallAccounts.");
        return new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>().UseNpgsql(value).Options);
    }
}