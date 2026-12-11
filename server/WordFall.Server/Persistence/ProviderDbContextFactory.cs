using Microsoft.EntityFrameworkCore;
using Npgsql;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

/// <summary>
/// Creates a context against one provider-specific database. All three database targets
/// must be configured and distinct; a shared database is rejected rather than tolerated.
/// </summary>
public sealed class ProviderDbContextFactory(IConfiguration configuration)
{
    private static readonly (string Provider, string ConnectionName)[] ProviderConnections =
    [
        (PlayerProviders.Vk, "WordFallVk"),
        (PlayerProviders.Yandex, "WordFallYandex"),
        (PlayerProviders.Guest, "WordFallGuest")
    ];

    public ProviderDbContext Create(string provider)
    {
        var selected = ProviderConnections.SingleOrDefault(x => x.Provider == provider);
        if (selected == default)
            throw new ArgumentOutOfRangeException(nameof(provider), "Unsupported player provider.");

        var targets = ProviderConnections.Select(x =>
        {
            var connectionString = configuration.GetConnectionString(x.ConnectionName);
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException($"ConnectionStrings:{x.ConnectionName} must be configured.");
            var parsed = new NpgsqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(parsed.Database))
                throw new InvalidOperationException($"ConnectionStrings:{x.ConnectionName} must select a database.");
            var host = parsed.Host ?? throw new InvalidOperationException(
                $"ConnectionStrings:{x.ConnectionName} must select a host.");
            if (string.IsNullOrWhiteSpace(host))
                throw new InvalidOperationException($"ConnectionStrings:{x.ConnectionName} must select a host.");
            return (x.Provider, Target: $"{host.ToLowerInvariant()}:{parsed.Port}/{parsed.Database.ToLowerInvariant()}",
                ConnectionString: connectionString);
        }).ToArray();

        if (targets.Select(x => x.Target).Distinct(StringComparer.Ordinal).Count() != ProviderConnections.Length)
            throw new InvalidOperationException("VK, Yandex and Guest must use three different PostgreSQL database targets.");

        var selectedConnection = targets.Single(x => x.Provider == provider).ConnectionString;
        var options = new DbContextOptionsBuilder<ProviderDbContext>()
            .UseNpgsql(selectedConnection)
            .Options;
        return new ProviderDbContext(options);
    }
}
