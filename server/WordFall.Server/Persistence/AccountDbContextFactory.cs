using Microsoft.EntityFrameworkCore;
using Npgsql;
namespace WordFall.Server.Persistence;
/// <summary>Creates the central account context and rejects reuse of a gameplay database.</summary>
public sealed class AccountDbContextFactory(IConfiguration configuration)
{
    public AccountDbContext Create()
    {
        var connectionString = configuration.GetConnectionString("WordFallAccounts");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:WordFallAccounts must be configured.");
        var accounts = new NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(accounts.Host) || string.IsNullOrWhiteSpace(accounts.Database))
            throw new InvalidOperationException("WordFallAccounts must select a PostgreSQL host and database.");
        foreach (var name in new[] { "WordFallVk", "WordFallYandex", "WordFallGuest" })
        {
            var value = configuration.GetConnectionString(name);
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"ConnectionStrings:{name} must be configured.");
            var provider = new NpgsqlConnectionStringBuilder(value);
            if (string.Equals(accounts.Host, provider.Host, StringComparison.OrdinalIgnoreCase) &&
                accounts.Port == provider.Port &&
                string.Equals(accounts.Database, provider.Database, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("WordFallAccounts must use a database distinct from every gameplay database.");
        }
        return new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>()
            .UseNpgsql(connectionString).Options);
    }
}