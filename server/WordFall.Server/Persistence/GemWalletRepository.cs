using System.Data;
using Microsoft.EntityFrameworkCore;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

public sealed record GemWallet(long PurchasedBalance, long FreeBalance)
{
    public long TotalBalance => checked(PurchasedBalance + FreeBalance);
}

/// <summary>
/// Provider-local Gems wallet. Credit methods are internal backend operations and must only be
/// called after the corresponding platform payment/ad event has been verified server-side.
/// </summary>
public sealed class GemWalletRepository(ProviderDbContextFactory databases)
{
    public async Task<GemWallet> GetAsync(
        string provider, string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = databases.Create(provider);
        var wallet = await db.GemWallets.AsNoTracking()
            .SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        return wallet is null
            ? new GemWallet(0, 0)
            : new GemWallet(wallet.PurchasedBalance, wallet.FreeBalance);
    }

    public Task<bool> CreditVerifiedPaymentAsync(
        string provider, string playerId, long gems, string paymentReference, string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        CreditAsync(provider, playerId, gems, "purchased", "payment", paymentReference,
            idempotencyKey, cancellationToken);

    public async Task<bool> GrantVerifiedAdRewardAsync(
        string provider, string playerId, long gems, string adEventReference, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidRequest(provider, playerId, gems, adEventReference, idempotencyKey)) return false;

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var previous = await db.GemLedger.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);
        if (previous is not null)
        {
            var same = previous.Bucket == "free" && previous.Reason == "rewarded_ad" &&
                previous.Source == "ad" && previous.ExternalReference == adEventReference;
            await transaction.RollbackAsync(cancellationToken);
            return same;
        }

        if (!await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var wallet = await db.GemWallets.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        if (wallet is null)
        {
            wallet = new GemWalletEntity { PlayerId = playerId, UpdatedAtUtc = now };
            db.GemWallets.Add(wallet);
        }

        var granted = Math.Min(gems, 500 - wallet.FreeBalance);
        if (granted <= 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        wallet.FreeBalance += granted;
        wallet.UpdatedAtUtc = now;
        db.GemLedger.Add(new GemLedgerEntity
        {
            PlayerId = playerId, Bucket = "free", Delta = granted, Reason = "rewarded_ad",
            Source = "ad", ExternalReference = adEventReference, IdempotencyKey = idempotencyKey,
            CreatedAtUtc = now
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

    /// <summary>
    /// Purchases a VK-only shop bundle. Free Gems are spent first, then purchased Gems.
    /// The debit, inventory grant and both ledgers commit atomically.
    /// </summary>
    public async Task<bool> PurchaseAsync(
        string provider, string playerId, string itemKey, int quantity, long priceGems,
        string idempotencyKey, CancellationToken cancellationToken = default)
    {
        if (provider != PlayerProviders.Vk || string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32 ||
            string.IsNullOrWhiteSpace(itemKey) || itemKey.Length > 64 || quantity is <= 0 or > 1000 ||
            priceGems is <= 0 or > 1_000_000 || string.IsNullOrWhiteSpace(idempotencyKey) ||
            idempotencyKey.Length > 110) return false;

        await using var db = databases.Create(PlayerProviders.Vk);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var previous = await db.InventoryTransactions.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);
        if (previous is not null)
        {
            var expectedMetadata = System.Text.Json.JsonSerializer.Serialize(new { priceGems });
            var same = previous.ItemKey == itemKey && previous.QuantityDelta == quantity &&
                previous.Reason == "shop_purchase" && previous.Metadata == expectedMetadata;
            await transaction.RollbackAsync(cancellationToken);
            return same;
        }

        if (!await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var wallet = await db.GemWallets.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        if (wallet is null || wallet.PurchasedBalance + wallet.FreeBalance < priceGems)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var freeSpent = Math.Min(wallet.FreeBalance, priceGems);
        var purchasedSpent = priceGems - freeSpent;
        var now = DateTimeOffset.UtcNow;
        wallet.FreeBalance -= freeSpent;
        wallet.PurchasedBalance -= purchasedSpent;
        wallet.UpdatedAtUtc = now;

        if (freeSpent > 0)
            db.GemLedger.Add(new GemLedgerEntity
            {
                PlayerId = playerId, Bucket = "free", Delta = -freeSpent, Reason = "shop_purchase",
                Source = "shop", ExternalReference = itemKey, IdempotencyKey = idempotencyKey + ":free",
                CreatedAtUtc = now
            });
        if (purchasedSpent > 0)
            db.GemLedger.Add(new GemLedgerEntity
            {
                PlayerId = playerId, Bucket = "purchased", Delta = -purchasedSpent, Reason = "shop_purchase",
                Source = "shop", ExternalReference = itemKey, IdempotencyKey = idempotencyKey + ":purchased",
                CreatedAtUtc = now
            });

        var item = await db.PlayerInventory.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.ItemKey == itemKey, cancellationToken);
        if (item is null)
        {
            item = new PlayerInventoryEntity { PlayerId = playerId, ItemKey = itemKey, Quantity = quantity, UpdatedAtUtc = now };
            db.PlayerInventory.Add(item);
        }
        else
        {
            item.Quantity = checked(item.Quantity + quantity);
            item.UpdatedAtUtc = now;
        }

        db.InventoryTransactions.Add(new InventoryTransactionEntity
        {
            PlayerId = playerId, ItemKey = itemKey, QuantityDelta = quantity, Reason = "shop_purchase",
            IdempotencyKey = idempotencyKey, Metadata = System.Text.Json.JsonSerializer.Serialize(new { priceGems }),
            CreatedAtUtc = now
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

    private async Task<bool> CreditAsync(
        string provider, string playerId, long gems, string bucket, string reason,
        string externalReference, string idempotencyKey, CancellationToken cancellationToken)
    {
        if (!IsValidRequest(provider, playerId, gems, externalReference, idempotencyKey)) return false;

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var previous = await db.GemLedger.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);
        if (previous is not null)
        {
            var same = previous.Bucket == bucket && previous.Delta == gems &&
                previous.Reason == reason && previous.Source == "payment" &&
                previous.ExternalReference == externalReference;
            await transaction.RollbackAsync(cancellationToken);
            return same;
        }

        if (!await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var wallet = await db.GemWallets.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        if (wallet is null)
        {
            wallet = new GemWalletEntity { PlayerId = playerId, UpdatedAtUtc = now };
            db.GemWallets.Add(wallet);
        }

        wallet.PurchasedBalance = checked(wallet.PurchasedBalance + gems);
        wallet.UpdatedAtUtc = now;
        db.GemLedger.Add(new GemLedgerEntity
        {
            PlayerId = playerId, Bucket = bucket, Delta = gems, Reason = reason,
            Source = "payment", ExternalReference = externalReference,
            IdempotencyKey = idempotencyKey, CreatedAtUtc = now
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

    private static bool IsValidRequest(
        string provider, string playerId, long gems, string externalReference, string idempotencyKey) =>
        PlayerProviders.IsSupported(provider) &&
        !string.IsNullOrWhiteSpace(playerId) && playerId.Length <= 32 &&
        gems is > 0 and <= 1_000_000 &&
        !string.IsNullOrWhiteSpace(externalReference) && externalReference.Length <= 128 &&
        !string.IsNullOrWhiteSpace(idempotencyKey) && idempotencyKey.Length <= 128;
}
