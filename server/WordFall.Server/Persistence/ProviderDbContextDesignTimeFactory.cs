using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

/// <summary>EF tooling factory; select exactly one provider with WORDFALL_PROVIDER.</summary>
public sealed class ProviderDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ProviderDbContext>
{
    public ProviderDbContext CreateDbContext(string[] args)
    {
        var provider = Environment.GetEnvironmentVariable("WORDFALL_PROVIDER");
        var connectionName = provider switch
        {
            PlayerProviders.Vk => "ConnectionStrings__WordFallVk",
            PlayerProviders.Yandex => "ConnectionStrings__WordFallYandex",
            PlayerProviders.Guest => "ConnectionStrings__WordFallGuest",
            _ => throw new InvalidOperationException("Set WORDFALL_PROVIDER to vk, yandex, or guest.")
        };
        var connectionString = Environment.GetEnvironmentVariable(connectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Environment variable {connectionName} must contain the selected provider database connection string.");

        var options = new DbContextOptionsBuilder<ProviderDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new ProviderDbContext(options);
    }
}
