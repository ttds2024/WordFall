using Microsoft.EntityFrameworkCore;

namespace WordFall.Server.Persistence;

public sealed class PlayerEconomyRepository(WordFallDbContext db)
{
    public async Task<IReadOnlyList<EconomyItem>> GetInventoryAsync(string playerId, CancellationToken cancellationToken = default)
    {
        if (!await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
        {
            db.Players.Add(new PlayerEntity { PlayerId = playerId });
            await db.SaveChangesAsync(cancellationToken);
        }
        return await db.PlayerInventory.AsNoTracking().Where(x => x.PlayerId == playerId).OrderBy(x => x.ItemKey)
            .Select(x => new EconomyItem(x.ItemKey, x.ItemKey, x.Quantity)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EconomyReward>> GetRewardCatalogAsync(CancellationToken cancellationToken = default)
        => await db.RewardCatalog.AsNoTracking().Where(x => x.Enabled).OrderBy(x => x.RewardKey)
            .Select(x => new EconomyReward(x.RewardKey, x.ItemKey, x.Quantity, x.Source, x.Enabled)).ToListAsync(cancellationToken);

    // Call only after validating the provider's signed server callback/SSV.
    public async Task<bool> GrantVerifiedRewardAsync(string provider, string providerEventId, string playerId,
        string rewardKey, CancellationToken cancellationToken = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var reward = await db.RewardCatalog.AsNoTracking().SingleOrDefaultAsync(
            x => x.RewardKey == rewardKey && x.Source == "rewarded_ad" && x.Enabled, cancellationToken);
        if (reward is null) return false;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"{playerId}:{rewardKey}:{DateTime.UtcNow:yyyy-MM-dd}"}, 0))",
            cancellationToken);
        if (reward.DailyLimit is not null)
        {
            var utcDay = DateTime.UtcNow.Date;
            var grantsToday = await db.AdRewardEvents.CountAsync(
                x => x.PlayerId == playerId && x.RewardKey == rewardKey && x.VerifiedAt >= utcDay,
                cancellationToken);
            if (grantsToday >= reward.DailyLimit.Value) return false;
        }
        if (await db.AdRewardEvents.AnyAsync(x => x.Provider == provider && x.ProviderEventId == providerEventId, cancellationToken))
            return false;

        if (!await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
            db.Players.Add(new PlayerEntity { PlayerId = playerId });

        db.AdRewardEvents.Add(new AdRewardEventEntity { Provider = provider, ProviderEventId = providerEventId,
            PlayerId = playerId, RewardKey = reward.RewardKey, ItemKey = reward.ItemKey, Quantity = reward.Quantity });
        var item = await db.PlayerInventory.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.ItemKey == reward.ItemKey, cancellationToken);
        if (item is null) db.PlayerInventory.Add(new PlayerInventoryEntity {
            PlayerId = playerId, ItemKey = reward.ItemKey, Quantity = reward.Quantity });
        else item.Quantity = checked(item.Quantity + reward.Quantity);

        db.InventoryTransactions.Add(new InventoryTransactionEntity { PlayerId = playerId, ItemKey = reward.ItemKey,
            QuantityDelta = reward.Quantity, Reason = "rewarded_ad", IdempotencyKey = $"{provider}:{providerEventId}" });
        try { await db.SaveChangesAsync(cancellationToken); await tx.CommitAsync(cancellationToken); return true; }
        catch (DbUpdateException) { await tx.RollbackAsync(cancellationToken); db.ChangeTracker.Clear(); return false; }
    }

    public async Task<bool> SpendItemAsync(string playerId, string itemKey, int quantity, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (quantity is <= 0 or > 1000 || string.IsNullOrWhiteSpace(idempotencyKey)) return false;
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var item = await db.PlayerInventory.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.ItemKey == itemKey, cancellationToken);
        if (item is null || item.Quantity < quantity) return false;
        item.Quantity -= quantity;
        db.InventoryTransactions.Add(new InventoryTransactionEntity { PlayerId = playerId, ItemKey = itemKey,
            QuantityDelta = -quantity, Reason = "match_spend", IdempotencyKey = idempotencyKey });
        try { await db.SaveChangesAsync(cancellationToken); await tx.CommitAsync(cancellationToken); return true; }
        catch (DbUpdateException) { await tx.RollbackAsync(cancellationToken); db.ChangeTracker.Clear(); return false; }
    }
}
