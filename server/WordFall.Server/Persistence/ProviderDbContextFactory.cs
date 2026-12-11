using Microsoft.EntityFrameworkCore;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

/// <summary>
/// Creates a context against one provider-specific database. There is deliberately
/// no fallback to a shared connection string: missing provider configuration fails closed.
/// </summary>
public sealed class ProviderDbContextFactory(IConfiguration configuration)
{
    public ProviderDbContext Create(string provider)
    {
        var connectionName = provider switch
        {
            PlayerProviders.Vk => "WordFallVk",
            PlayerProviders.Yandex => "WordFallYandex",
            PlayerProviders.Guest => "WordFallGuest",
            _ => throw new ArgumentOutOfRangeException(nameof(provider), "Unsupported player provider.")
        };

        var connectionString = configuration.GetConnectionString(connectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"ConnectionStrings:{connectionName} must be configured; shared provider databases are not supported.");

        var options = new DbContextOptionsBuilder<ProviderDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure())
            .Options;
        return new ProviderDbContext(options);
    }
}
