using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace WordFall.Server.Persistence;

public sealed record LegacyVkEconomyImportReport(
    int WalletsImported,
    int InventoryItemsImported,
    int RewardCatalogRowsImported,
    int AdRewardEventsImported,
    int InventoryTransactionsImported,
    int PaymentsImported,
    int PaymentEventsImported);

/// <summary>
/// Imports normalized legacy economy rows only for PlayerIds already mapped to VK identities.
/// Unknown/ambiguous players are skipped; conflicting destination rows abort the transaction.
/// </summary>
public static class LegacyVkEconomyImporter
{
    private const string RequiredMigration = "202612110002_AddProviderEconomy";

    private sealed record WalletRow(string PlayerId, string Currency, long Balance, DateTimeOffset UpdatedAt);
    private sealed record InventoryRow(string PlayerId, string ItemKey, long Quantity, DateTimeOffset UpdatedAt);
    private sealed record RewardRow(string RewardKey, string ItemKey, int Quantity, string Source, bool Enabled, int? DailyLimit);
    private sealed record AdEventRow(string Provider, string EventId, string PlayerId, string RewardKey,
        string ItemKey, int Quantity, DateTimeOffset VerifiedAt);
    private sealed record InventoryTxRow(string PlayerId, string ItemKey, long Delta, string Reason,
        string IdempotencyKey, string Metadata, DateTimeOffset CreatedAt);
    private sealed record PaymentRow(long Id, string PlayerId, string Provider, string ProviderPaymentId,
        string ProductKey, string Status, DateTimeOffset CreatedAt, DateTimeOffset? VerifiedAt);
    private sealed record PaymentEventRow(string Provider, string EventId, long PaymentId,
        byte[] PayloadHash, DateTimeOffset ReceivedAt);

    public static async Task<LegacyVkEconomyImportReport> ImportAsync(
        string legacyConnectionString, string vkConnectionString,
        CancellationToken cancellationToken = default)
    {
        await using var source = new NpgsqlConnection(legacyConnectionString);
        await source.OpenAsync(cancellationToken);
        await using var sourceTransaction = await source.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var wallets = await ReadTableAsync(source, sourceTransaction, "player_wallets",
            "SELECT player_id, currency_code, balance, updated_at FROM public.player_wallets",
            r => new WalletRow(r.GetString(0), r.GetString(1), r.GetInt64(2), Timestamp(r, 3)), cancellationToken);
        var inventory = await ReadTableAsync(source, sourceTransaction, "player_inventory",
            "SELECT player_id, item_key, quantity, updated_at FROM public.player_inventory",
            r => new InventoryRow(r.GetString(0), r.GetString(1), r.GetInt64(2), Timestamp(r, 3)), cancellationToken);
        var rewards = await ReadTableAsync(source, sourceTransaction, "reward_catalog",
            "SELECT reward_key, item_key, quantity, source, enabled, daily_limit FROM public.reward_catalog",
            r => new RewardRow(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetString(3),
                r.GetBoolean(4), r.IsDBNull(5) ? null : r.GetInt32(5)), cancellationToken);
        var adEvents = await ReadTableAsync(source, sourceTransaction, "ad_reward_events",
            "SELECT provider, provider_event_id, player_id, reward_key, item_key, quantity, verified_at FROM public.ad_reward_events",
            r => new AdEventRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetInt32(5), Timestamp(r, 6)), cancellationToken);
        var inventoryTransactions = await ReadTableAsync(source, sourceTransaction, "inventory_transactions",
            "SELECT player_id, item_key, quantity_delta, reason, idempotency_key, metadata::text, created_at FROM public.inventory_transactions",
            r => new InventoryTxRow(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3),
                r.GetString(4), r.GetString(5), Timestamp(r, 6)), cancellationToken);
        var payments = await ReadTableAsync(source, sourceTransaction, "payment_transactions",
            "SELECT payment_id, player_id, provider, provider_payment_id, product_key, status, created_at, verified_at FROM public.payment_transactions",
            r => new PaymentRow(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetString(5), Timestamp(r, 6), r.IsDBNull(7) ? null : Timestamp(r, 7)),
            cancellationToken);
        var paymentEvents = await ReadTableAsync(source, sourceTransaction, "platform_payment_events",
            "SELECT provider, provider_event_id, payment_id, payload_hash, received_at FROM public.platform_payment_events",
            r => new PaymentEventRow(r.GetString(0), r.GetString(1), r.GetInt64(2),
                (byte[])r.GetValue(3), Timestamp(r, 4)), cancellationToken);

        await sourceTransaction.CommitAsync(cancellationToken);

        var options = new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(vkConnectionString).Options;
        await using var db = new ProviderDbContext(options);
        var applied = await db.Database.GetAppliedMigrationsAsync(cancellationToken);
        if (!applied.Contains(RequiredMigration, StringComparer.Ordinal))
            throw new InvalidOperationException(
                $"VK database must have migration {RequiredMigration} applied before importing economy data.");

        var vkPlayerIds = await db.ExternalIdentities.AsNoTracking()
            .Select(x => x.PlayerId).Distinct().ToHashSetAsync(cancellationToken);
        if (vkPlayerIds.Count == 0)
            return new LegacyVkEconomyImportReport(0, 0, 0, 0, 0, 0, 0);

        await using var transaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);

        var walletCount = 0;
        var inventoryCount = 0;
        var rewardCount = 0;
        var adEventCount = 0;
        var inventoryTxCount = 0;
        var paymentCount = 0;
        var paymentEventCount = 0;
        var paymentIdMap = new Dictionary<long, long>();

        foreach (var row in rewards)
        {
            var existing = await db.RewardCatalog.SingleOrDefaultAsync(x => x.RewardKey == row.RewardKey, cancellationToken);
            if (existing is null)
            {
                db.RewardCatalog.Add(new RewardCatalogEntity {
                    RewardKey = row.RewardKey, ItemKey = row.ItemKey, Quantity = row.Quantity,
                    Source = row.Source, Enabled = row.Enabled, DailyLimit = row.DailyLimit
                });
                rewardCount++;
            }
            else if (existing.ItemKey != row.ItemKey || existing.Quantity != row.Quantity ||
                     existing.Source != row.Source || existing.Enabled != row.Enabled ||
                     existing.DailyLimit != row.DailyLimit)
                throw new InvalidOperationException($"Reward catalog conflict for '{row.RewardKey}'.");
        }

        foreach (var row in wallets.Where(x => vkPlayerIds.Contains(x.PlayerId)))
        {
            var existing = await db.PlayerWallets.SingleOrDefaultAsync(x => x.PlayerId == row.PlayerId, cancellationToken);
            if (existing is null)
            {
                db.PlayerWallets.Add(new PlayerWalletEntity {
                    PlayerId = row.PlayerId, CurrencyCode = row.Currency, Balance = row.Balance, UpdatedAtUtc = row.UpdatedAt
                });
                walletCount++;
            }
            else if (existing.CurrencyCode != row.Currency || existing.Balance != row.Balance)
                throw new InvalidOperationException($"Wallet conflict for VK PlayerId '{row.PlayerId}'.");
        }

        foreach (var row in inventory.Where(x => vkPlayerIds.Contains(x.PlayerId)))
        {
            var existing = await db.PlayerInventory.SingleOrDefaultAsync(
                x => x.PlayerId == row.PlayerId && x.ItemKey == row.ItemKey, cancellationToken);
            if (existing is null)
            {
                db.PlayerInventory.Add(new PlayerInventoryEntity {
                    PlayerId = row.PlayerId, ItemKey = row.ItemKey, Quantity = row.Quantity, UpdatedAtUtc = row.UpdatedAt
                });
                inventoryCount++;
            }
            else if (existing.Quantity < row.Quantity)
                throw new InvalidOperationException($"Inventory conflict for VK PlayerId '{row.PlayerId}', item '{row.ItemKey}': destination quantity is lower than the legacy snapshot.");
        }

        foreach (var row in adEvents.Where(x => vkPlayerIds.Contains(x.PlayerId)))
        {
            var existing = await db.AdRewardEvents.SingleOrDefaultAsync(
                x => x.Provider == row.Provider && x.ProviderEventId == row.EventId, cancellationToken);
            if (existing is null)
            {
                db.AdRewardEvents.Add(new AdRewardEventEntity {
                    Provider = row.Provider, ProviderEventId = row.EventId, PlayerId = row.PlayerId,
                    RewardKey = row.RewardKey, ItemKey = row.ItemKey, Quantity = row.Quantity, VerifiedAtUtc = row.VerifiedAt
                });
                adEventCount++;
            }
            else if (existing.PlayerId != row.PlayerId || existing.RewardKey != row.RewardKey ||
                     existing.ItemKey != row.ItemKey || existing.Quantity != row.Quantity)
                throw new InvalidOperationException($"Ad reward event conflict for '{row.Provider}/{row.EventId}'.");
        }

        foreach (var row in inventoryTransactions.Where(x => vkPlayerIds.Contains(x.PlayerId)))
        {
            var existing = await db.InventoryTransactions.SingleOrDefaultAsync(
                x => x.PlayerId == row.PlayerId && x.IdempotencyKey == row.IdempotencyKey, cancellationToken);
            if (existing is null)
            {
                db.InventoryTransactions.Add(new InventoryTransactionEntity {
                    PlayerId = row.PlayerId, ItemKey = row.ItemKey, QuantityDelta = row.Delta,
                    Reason = row.Reason, IdempotencyKey = row.IdempotencyKey, Metadata = row.Metadata,
                    CreatedAtUtc = row.CreatedAt
                });
                inventoryTxCount++;
            }
            else if (existing.ItemKey != row.ItemKey || existing.QuantityDelta != row.Delta ||
                     existing.Reason != row.Reason || existing.Metadata != row.Metadata)
                throw new InvalidOperationException($"Inventory ledger conflict for VK PlayerId '{row.PlayerId}'.");
        }

        foreach (var row in payments.Where(x => vkPlayerIds.Contains(x.PlayerId)))
        {
            var existing = await db.PaymentTransactions.SingleOrDefaultAsync(
                x => x.Provider == row.Provider && x.ProviderPaymentId == row.ProviderPaymentId, cancellationToken);
            if (existing is not null)
            {
                if (existing.PlayerId != row.PlayerId || existing.ProductKey != row.ProductKey || existing.Status != row.Status)
                    throw new InvalidOperationException($"Payment conflict for '{row.Provider}/{row.ProviderPaymentId}'.");
                paymentIdMap[row.Id] = existing.PaymentId;
                continue;
            }

            var idCollision = await db.PaymentTransactions.AnyAsync(x => x.PaymentId == row.Id, cancellationToken);
            if (idCollision) throw new InvalidOperationException($"Payment ID {row.Id} is already used by another VK payment.");
            db.PaymentTransactions.Add(new PaymentTransactionEntity {
                PaymentId = row.Id, PlayerId = row.PlayerId, Provider = row.Provider,
                ProviderPaymentId = row.ProviderPaymentId, ProductKey = row.ProductKey,
                Status = row.Status, CreatedAtUtc = row.CreatedAt, VerifiedAtUtc = row.VerifiedAt
            });
            paymentIdMap[row.Id] = row.Id;
            paymentCount++;
        }

        foreach (var row in paymentEvents)
        {
            if (!paymentIdMap.TryGetValue(row.PaymentId, out var mappedPaymentId)) continue;
            var existing = await db.PlatformPaymentEvents.SingleOrDefaultAsync(
                x => x.Provider == row.Provider && x.ProviderEventId == row.EventId, cancellationToken);
            if (existing is null)
            {
                db.PlatformPaymentEvents.Add(new PlatformPaymentEventEntity {
                    Provider = row.Provider, ProviderEventId = row.EventId, PaymentId = mappedPaymentId,
                    PayloadHash = row.PayloadHash, ReceivedAtUtc = row.ReceivedAt
                });
                paymentEventCount++;
            }
            else if (existing.PaymentId != mappedPaymentId ||
                     !existing.PayloadHash.SequenceEqual(row.PayloadHash))
                throw new InvalidOperationException($"Platform payment event conflict for '{row.Provider}/{row.EventId}'.");
        }

        await db.SaveChangesAsync(cancellationToken);
        if (paymentCount > 0)
            await db.Database.ExecuteSqlRawAsync("""
                SELECT setval(pg_get_serial_sequence('payment_transactions', 'payment_id'),
                    GREATEST(COALESCE((SELECT MAX(payment_id) FROM payment_transactions), 1), 1), true)
                """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new LegacyVkEconomyImportReport(walletCount, inventoryCount, rewardCount,
            adEventCount, inventoryTxCount, paymentCount, paymentEventCount);
    }

    private static async Task<List<T>> ReadTableAsync<T>(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string table, string sql, Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        await using var exists = new NpgsqlCommand(
            "SELECT to_regclass(@table_name) IS NOT NULL", connection, transaction);
        exists.Parameters.AddWithValue("table_name", $"public.{table}");
        if (await exists.ExecuteScalarAsync(cancellationToken) is not true) return [];

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken)) rows.Add(map(reader));
        return rows;
    }

    private static DateTimeOffset Timestamp(NpgsqlDataReader reader, int ordinal)
    {
        var value = reader.GetDateTime(ordinal);
        return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
