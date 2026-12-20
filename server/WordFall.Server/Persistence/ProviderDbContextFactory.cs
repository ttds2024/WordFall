using Microsoft.EntityFrameworkCore;
using Npgsql;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

/// <summary>
/// Creates a context against one provider-specific database. Only the requested provider
/// must be configured; any other configured provider targets must remain distinct.
/// This permits a Guest-only staging server without VK/Yandex database credentials.
/// </summary>
public sealed class ProviderDbContextFactory(IConfiguration configuration)
{
    private bool GuestOnlyMode => configuration.GetValue<bool>("Testing:GuestOnlyMode");
    private static readonly (string Provider, string ConnectionName)[] ProviderConnections =
    [
        (PlayerProviders.Vk, "WordFallVk"),
        (PlayerProviders.Yandex, "WordFallYandex"),
        (PlayerProviders.Guest, "WordFallGuest")
    ];

    public ProviderDbContext Create(string provider)
    {
        if (GuestOnlyMode && provider != PlayerProviders.Guest)
            throw new InvalidOperationException(
                $"Provider '{provider}' is disabled because Testing:GuestOnlyMode is enabled.");

        var selected = ProviderConnections.SingleOrDefault(x => x.Provider == provider);
        if (selected == default)
            throw new ArgumentOutOfRangeException(nameof(provider), "Unsupported player provider.");

        var configuredTargets = new List<(string Provider, string Target, string ConnectionString)>();
        foreach (var entry in ProviderConnections)
        {
            var connectionString = configuration.GetConnectionString(entry.ConnectionName);
            if (string.IsNullOrWhiteSpace(connectionString))
                continue;

            var parsed = new NpgsqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(parsed.Database))
                throw new InvalidOperationException(
                    $"ConnectionStrings:{entry.ConnectionName} must select a database.");
            if (string.IsNullOrWhiteSpace(parsed.Host))
                throw new InvalidOperationException(
                    $"ConnectionStrings:{entry.ConnectionName} must select a host.");

            configuredTargets.Add((
                entry.Provider,
                $"{parsed.Host.ToLowerInvariant()}:{parsed.Port}/{parsed.Database.ToLowerInvariant()}",
                connectionString));
        }

        if (configuredTargets.Select(x => x.Target).Distinct(StringComparer.Ordinal).Count() != configuredTargets.Count)
            throw new InvalidOperationException(
                "Configured VK, Yandex and Guest connections must use different PostgreSQL database targets.");

        var selectedTarget = configuredTargets.SingleOrDefault(x => x.Provider == provider);
        if (selectedTarget == default)
            throw new InvalidOperationException(
                $"ConnectionStrings:{selected.ConnectionName} must be configured.");

        var options = new DbContextOptionsBuilder<ProviderDbContext>()
            .UseNpgsql(selectedTarget.ConnectionString)
            .Options;
        return new ProviderDbContext(options);
    }
}
