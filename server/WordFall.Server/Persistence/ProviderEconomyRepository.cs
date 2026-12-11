using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

public sealed record EconomyItem(string ItemKey, string DisplayName, long Quantity);
public sealed record EconomyReward(string RewardKey, string ItemKey, int Quantity, string Source, bool Enabled);
public sealed record EconomyWallet(string CurrencyCode, long Balance);

/// <summary>Provider-local wallet, inventory, reward and transaction persistence via EF Core.</summary>
public sealed class ProviderEconomyRepository(ProviderDbContextFactory databases)
{
    public async Task<IReadOnlyList<EconomyItem>> GetInventoryAsync(
        string provider, string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = databases.Create(provider);
        if (!await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken)) return [];
        return await db.PlayerInventory.AsNoTracking()
            .Where(x => x.PlayerId == playerId)
            .OrderBy(x => x.ItemKey)
            .Select(x => new EconomyItem(x.ItemKey, x.ItemKey, x.Quantity))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EconomyReward>> GetRewardCatalogAsync(
        string provider, CancellationToken cancellationToken = default)
    {
        await using var db = databases.Create(provider);
        return await db.RewardCatalog.AsNoTracking()
            .Where(x => x.Enabled)
            .OrderBy(x => x.RewardKey)
            .Select(x => new EconomyReward(x.RewardKey, x.ItemKey, x.Quantity, x.Source, x.Enabled))
            .ToListAsync(cancellationToken);
    }

    public async Task<EconomyWallet> GetWalletAsync(
        string provider, string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = databases.Create(provider);
        var wallet = await db.PlayerWallets.AsNoTracking()
            .SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        return wallet is null ? new EconomyWallet("COIN", 0) :
            new EconomyWallet(wallet.CurrencyCode, wallet.Balance);
    }

    /// <summary>Call only after a trusted ad provider's signed server-side callback has been verified.</summary>
    public async Task<bool> GrantVerifiedRewardAsync(
        string provider, string providerEventId, string playerId, string rewardKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(provider) || provider.Length > 32 ||
            string.IsNullOrWhiteSpace(providerEventId) || providerEventId.Length > 128 ||
            string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32 ||
            string.IsNullOrWhiteSpace(rewardKey) || rewardKey.Length > 64)
            return false;

        await using var db = databases.Create(provider: PlayerProvidersForDatabase(playerId, provider));
        return await GrantVerifiedRewardInDatabaseAsync(db, provider, providerEventId, playerId, rewardKey, cancellationToken);
    }

    /// <summary>
    /// Ad network name and identity database provider are separate dimensions. The caller must
    /// pass the authenticated account provider to this overload.
    /// </summary>
    public async Task<bool> GrantVerifiedRewardAsync(
        string databaseProvider, string adProvider, string providerEventId, string playerId, string rewardKey,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidDatabaseProvider(databaseProvider) || string.IsNullOrWhiteSpace(adProvider) ||
            adProvider.Length > 32 || string.IsNullOrWhiteSpace(providerEventId) || providerEventId.Length > 128 ||
            string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32 ||
            string.IsNullOrWhiteSpace(rewardKey) || rewardKey.Length > 64)
            return false;

        await using var db = databases.Create(databaseProvider);
        return await GrantVerifiedRewardInDatabaseAsync(db, adProvider, providerEventId, playerId, rewardKey, cancellationToken);
    }

    public async Task<bool> SpendItemAsync(
        string provider, string playerId, string itemKey, int quantity, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidDatabaseProvider(provider) || string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32 ||
            string.IsNullOrWhiteSpace(itemKey) || itemKey.Length > 64 ||
            quantity is <= 0 or > 1000 || string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 128)
            return false;

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var previous = await db.InventoryTransactions.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);
        if (previous is not null)
        {
            var sameRequest = previous.ItemKey == itemKey &&
                previous.QuantityDelta == -quantity && previous.Reason == "match_spend";
            await transaction.RollbackAsync(cancellationToken);
            return sameRequest;
        }

        var item = await db.PlayerInventory.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.ItemKey == itemKey, cancellationToken);
        if (item is null || item.Quantity < quantity)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        item.Quantity -= quantity;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        db.InventoryTransactions.Add(new InventoryTransactionEntity
        {
            PlayerId = playerId,
            ItemKey = itemKey,
            QuantityDelta = -quantity,
            Reason = "match_spend",
            IdempotencyKey = idempotencyKey,
            CreatedAtUtc = DateTimeOffset.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
    }

    private static async Task<bool> GrantVerifiedRewardInDatabaseAsync(
        ProviderDbContext db, string adProvider, string providerEventId, string playerId,
        string rewardKey, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        if (await db.AdRewardEvents.AnyAsync(
            x => x.Provider == adProvider && x.ProviderEventId == providerEventId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return true;
        }

        var reward = await db.RewardCatalog.AsNoTracking().SingleOrDefaultAsync(
            x => x.RewardKey == rewardKey && x.Source == "rewarded_ad" && x.Enabled, cancellationToken);
        if (reward is null || !await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        if (reward.DailyLimit is not null)
        {
            var dayStart = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
            var grantsToday = await db.AdRewardEvents.CountAsync(
                x => x.PlayerId == playerId && x.RewardKey == rewardKey && x.VerifiedAtUtc >= dayStart,
                cancellationToken);
            if (grantsToday >= reward.DailyLimit.Value)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        var now = DateTimeOffset.UtcNow;
        var item = await db.PlayerInventory.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.ItemKey == reward.ItemKey, cancellationToken);
        if (item is null)
        {
            item = new PlayerInventoryEntity
            {
                PlayerId = playerId, ItemKey = reward.ItemKey, Quantity = reward.Quantity, UpdatedAtUtc = now
            };
            db.PlayerInventory.Add(item);
        }
        else
        {
            item.Quantity = checked(item.Quantity + reward.Quantity);
            item.UpdatedAtUtc = now;
        }

        var ledgerKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{adProvider}:{providerEventId}")));
        db.AdRewardEvents.Add(new AdRewardEventEntity
        {
            Provider = adProvider, ProviderEventId = providerEventId, PlayerId = playerId,
            RewardKey = reward.RewardKey, ItemKey = reward.ItemKey, Quantity = reward.Quantity, VerifiedAtUtc = now
        });
        db.InventoryTransactions.Add(new InventoryTransactionEntity
        {
            PlayerId = playerId, ItemKey = reward.ItemKey, QuantityDelta = reward.Quantity,
            Reason = "rewarded_ad", IdempotencyKey = ledgerKey, CreatedAtUtc = now
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
    }

    private static bool IsValidDatabaseProvider(string provider) =>
        provider is "vk" or "yandex" or "guest";

    // Deliberately prevents the legacy overload from deriving account database from an ad network name.
    private static string PlayerProvidersForDatabase(string playerId, string adProvider) =>
        throw new InvalidOperationException("Pass the authenticated database provider separately.");
}
