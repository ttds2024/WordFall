using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

public sealed record GemWallet(long Balance);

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
        return wallet is null ? new GemWallet(0) : new GemWallet(wallet.Balance);
    }

    public async Task<bool> IsDailyRewardedAdAvailableAsync(
        string provider, string playerId, CancellationToken cancellationToken = default)
    {
        if (provider != PlayerProviders.Vk || string.IsNullOrWhiteSpace(playerId)) return false;

        await using var db = databases.Create(provider);
        var dayStart = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
        return !await db.GemLedger.AnyAsync(
            x => x.PlayerId == playerId && x.Reason == "rewarded_ad" &&
                x.Source == "ad" && x.CreatedAtUtc >= dayStart,
            cancellationToken);
    }

    /// <summary>Credits the once-per-UTC-day VK rewarded-video bonus.</summary>
    public async Task<bool> GrantDailyRewardedAdAsync(
        string provider, string playerId, string adEventId, CancellationToken cancellationToken = default)
    {
        if (provider != PlayerProviders.Vk || string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32 ||
            !Guid.TryParse(adEventId, out _) || adEventId.Length > 64) return false;

        const long rewardGems = 25;
        var idempotencyKey = $"rewarded-ad:{adEventId}";
        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({playerId}, 0))", cancellationToken);

        var previous = await db.GemLedger.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);
        if (previous is not null)
        {
            var same = previous.Bucket == "unified" && previous.Delta == rewardGems &&
                previous.Reason == "rewarded_ad" && previous.Source == "ad" &&
                previous.ExternalReference == adEventId;
            await transaction.RollbackAsync(cancellationToken);
            return same;
        }

        var now = DateTimeOffset.UtcNow;
        var dayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var alreadyClaimed = await db.GemLedger.AnyAsync(
            x => x.PlayerId == playerId && x.Reason == "rewarded_ad" &&
                x.Source == "ad" && x.CreatedAtUtc >= dayStart,
            cancellationToken);
        if (alreadyClaimed || !await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var wallet = await db.GemWallets.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        if (wallet is null)
        {
            wallet = new GemWalletEntity { PlayerId = playerId, UpdatedAtUtc = now };
            db.GemWallets.Add(wallet);
        }

        wallet.Balance = checked(wallet.Balance + rewardGems);
        wallet.UpdatedAtUtc = now;
        db.GemLedger.Add(new GemLedgerEntity
        {
            PlayerId = playerId, Bucket = "unified", Delta = rewardGems, Reason = "rewarded_ad",
            Source = "ad", ExternalReference = adEventId, IdempotencyKey = idempotencyKey,
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public Task<bool> CreditVerifiedPaymentAsync(
        string provider, string playerId, long gems, string paymentReference, string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        CreditAsync(provider, playerId, gems, "payment", paymentReference,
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
            var same = previous.Bucket == "unified" && previous.Delta == gems && previous.Reason == "rewarded_ad" &&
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

        wallet.Balance = checked(wallet.Balance + gems);
        wallet.UpdatedAtUtc = now;
        db.GemLedger.Add(new GemLedgerEntity
        {
            PlayerId = playerId, Bucket = "unified", Delta = gems, Reason = "rewarded_ad",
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
    /// Purchases a VK-only shop bundle using the unified Gems balance.
    /// The debit, inventory grant and both ledgers commit atomically.
    /// Serialization failures are retried so a concurrent duplicate request can observe
    /// the first request's committed idempotency records and return its result.
    /// </summary>
    public async Task<bool> PurchaseAsync(
        string provider, string playerId, string itemKey, int quantity, long priceGems,
        string idempotencyKey, CancellationToken cancellationToken = default)
    {
        if (provider != PlayerProviders.Vk || string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32 ||
            string.IsNullOrWhiteSpace(itemKey) || itemKey.Length > 64 || quantity is <= 0 or > 1000 ||
            priceGems is <= 0 or > 1_000_000 || string.IsNullOrWhiteSpace(idempotencyKey) ||
            idempotencyKey.Length > 110) return false;

        const int maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                return await PurchaseOnceAsync(playerId, itemKey, quantity, priceGems,
                    idempotencyKey, cancellationToken);
            }
            catch (Exception exception) when (IsSerializationFailure(exception) && attempt < maxAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25 * attempt), cancellationToken);
            }
        }

        // A persistent serialization failure is not a successful purchase. The client can retry
        // with the same idempotency key and will receive the committed result if one exists.
        return false;
    }

    /// <summary>
    /// Sells one owned VK Shop item back for its server-configured Gems price.
    /// The inventory debit, wallet credit and both ledger records commit atomically.
    /// </summary>
    public async Task<bool> SellAsync(
        string provider, string playerId, string itemKey, int quantity, long refundGems,
        string idempotencyKey, CancellationToken cancellationToken = default)
    {
        if (provider != PlayerProviders.Vk || string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32 ||
            string.IsNullOrWhiteSpace(itemKey) || itemKey.Length > 64 || quantity != 1 ||
            refundGems is <= 0 or > 1_000_000 || string.IsNullOrWhiteSpace(idempotencyKey) ||
            idempotencyKey.Length > 110) return false;

        await using var db = databases.Create(PlayerProviders.Vk);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({playerId}, 0))", cancellationToken);

        var previousInventory = await db.InventoryTransactions.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);
        var previousLedger = await db.GemLedger.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);
        if (previousInventory is not null || previousLedger is not null)
        {
            var same = previousInventory is not null && previousLedger is not null &&
                previousInventory.ItemKey == itemKey && previousInventory.QuantityDelta == -quantity &&
                previousInventory.Reason == "shop_sell" &&
                HasExpectedPriceMetadata(previousInventory.Metadata, refundGems) &&
                previousLedger.Bucket == "unified" && previousLedger.Delta == refundGems &&
                previousLedger.Reason == "shop_sell" && previousLedger.Source == "shop" &&
                previousLedger.ExternalReference == itemKey;
            await transaction.RollbackAsync(cancellationToken);
            return same;
        }

        if (!await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var item = await db.PlayerInventory.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.ItemKey == itemKey, cancellationToken);
        if (item is null || item.Quantity < quantity)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var wallet = await db.GemWallets.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        if (wallet is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        item.Quantity -= quantity;
        item.UpdatedAtUtc = now;
        if (item.Quantity == 0) db.PlayerInventory.Remove(item);

        wallet.Balance = checked(wallet.Balance + refundGems);
        wallet.UpdatedAtUtc = now;
        db.GemLedger.Add(new GemLedgerEntity
        {
            PlayerId = playerId, Bucket = "unified", Delta = refundGems, Reason = "shop_sell",
            Source = "shop", ExternalReference = itemKey, IdempotencyKey = idempotencyKey,
            CreatedAtUtc = now
        });
        db.InventoryTransactions.Add(new InventoryTransactionEntity
        {
            PlayerId = playerId, ItemKey = itemKey, QuantityDelta = -quantity, Reason = "shop_sell",
            IdempotencyKey = idempotencyKey, Metadata = JsonSerializer.Serialize(new { priceGems = refundGems }),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<bool> PurchaseOnceAsync(
        string playerId, string itemKey, int quantity, long priceGems,
        string idempotencyKey, CancellationToken cancellationToken)
    {
        await using var db = databases.Create(PlayerProviders.Vk);
        // Serialize all Shop mutations for this player. ReadCommitted gives each statement a
        // fresh snapshot after the advisory lock is acquired, so a duplicate request sees the
        // first request's committed idempotency records instead of acting on a stale snapshot.
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({playerId}, 0))", cancellationToken);

        var previousInventory = await db.InventoryTransactions.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);
        var previousLedger = await db.GemLedger.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == idempotencyKey, cancellationToken);

        if (previousInventory is not null || previousLedger is not null)
        {
            var same = previousInventory is not null && previousLedger is not null &&
                previousInventory.ItemKey == itemKey && previousInventory.QuantityDelta == quantity &&
                previousInventory.Reason == "shop_purchase" &&
                HasExpectedPriceMetadata(previousInventory.Metadata, priceGems) &&
                previousLedger.Bucket == "unified" && previousLedger.Delta == -priceGems &&
                previousLedger.Reason == "shop_purchase" && previousLedger.Source == "shop" &&
                previousLedger.ExternalReference == itemKey;
            await transaction.RollbackAsync(cancellationToken);
            return same;
        }

        if (!await db.Players.AnyAsync(x => x.PlayerId == playerId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var wallet = await db.GemWallets.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
        if (wallet is null || wallet.Balance < priceGems)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        wallet.Balance -= priceGems;
        wallet.UpdatedAtUtc = now;
        db.GemLedger.Add(new GemLedgerEntity
        {
            PlayerId = playerId, Bucket = "unified", Delta = -priceGems, Reason = "shop_purchase",
            Source = "shop", ExternalReference = itemKey, IdempotencyKey = idempotencyKey,
            CreatedAtUtc = now
        });

        var item = await db.PlayerInventory.SingleOrDefaultAsync(
            x => x.PlayerId == playerId && x.ItemKey == itemKey, cancellationToken);
        if (item is null)
        {
            item = new PlayerInventoryEntity
            {
                PlayerId = playerId, ItemKey = itemKey, Quantity = quantity, UpdatedAtUtc = now
            };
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

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static bool HasExpectedPriceMetadata(string metadata, long priceGems)
    {
        try
        {
            using var document = JsonDocument.Parse(metadata);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("priceGems", out var value) &&
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt64(out var storedPrice) &&
                storedPrice == priceGems;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsSerializationFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres &&
                postgres.SqlState == PostgresErrorCodes.SerializationFailure)
                return true;
        }

        return false;
    }

    private async Task<bool> CreditAsync(
        string provider, string playerId, long gems, string reason,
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
            var same = previous.Bucket == "unified" && previous.Delta == gems &&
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

        wallet.Balance = checked(wallet.Balance + gems);
        wallet.UpdatedAtUtc = now;
        db.GemLedger.Add(new GemLedgerEntity
        {
            PlayerId = playerId, Bucket = "unified", Delta = gems, Reason = reason,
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
