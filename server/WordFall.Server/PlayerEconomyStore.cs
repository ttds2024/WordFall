using Npgsql;

namespace WordFall.Server;

public sealed record EconomyItem(string ItemKey, string DisplayName, long Quantity);
public sealed record EconomyReward(string RewardKey, string ItemKey, int Quantity, string Source, bool Enabled);

/// <summary>
/// Normalized, server-authoritative player economy. All balance changes are transactional
/// and recorded in an append-only ledger; provider event IDs make grants idempotent.
/// </summary>
public sealed class PlayerEconomyStore
{
    private readonly NpgsqlDataSource dataSource;

    public PlayerEconomyStore(string connectionString) => dataSource = NpgsqlDataSource.Create(connectionString);

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS players (
                player_id text PRIMARY KEY,
                created_at timestamptz NOT NULL DEFAULT now()
            );

            CREATE TABLE IF NOT EXISTS player_identities (
                identity_id bigserial PRIMARY KEY,
                player_id text NOT NULL REFERENCES players(player_id) ON DELETE CASCADE,
                provider text NOT NULL,
                provider_subject_hash bytea NOT NULL,
                provider_subject_ciphertext bytea,
                linked_at timestamptz NOT NULL DEFAULT now(),
                UNIQUE(provider, provider_subject_hash)
            );
            CREATE INDEX IF NOT EXISTS ix_player_identities_player ON player_identities(player_id);

            CREATE TABLE IF NOT EXISTS player_wallets (
                player_id text PRIMARY KEY REFERENCES players(player_id) ON DELETE CASCADE,
                currency_code text NOT NULL,
                balance bigint NOT NULL DEFAULT 0 CHECK (balance >= 0),
                updated_at timestamptz NOT NULL DEFAULT now()
            );

            CREATE TABLE IF NOT EXISTS player_inventory (
                player_id text NOT NULL REFERENCES players(player_id) ON DELETE CASCADE,
                item_key text NOT NULL,
                quantity bigint NOT NULL DEFAULT 0 CHECK (quantity >= 0),
                updated_at timestamptz NOT NULL DEFAULT now(),
                PRIMARY KEY(player_id, item_key)
            );

            CREATE TABLE IF NOT EXISTS reward_catalog (
                reward_key text PRIMARY KEY,
                item_key text NOT NULL,
                quantity integer NOT NULL CHECK (quantity > 0),
                source text NOT NULL CHECK (source IN ('rewarded_ad', 'game_reward', 'currency')),
                enabled boolean NOT NULL DEFAULT true,
                daily_limit integer CHECK (daily_limit IS NULL OR daily_limit > 0)
            );

            CREATE TABLE IF NOT EXISTS ad_reward_events (
                event_id bigserial PRIMARY KEY,
                provider text NOT NULL,
                provider_event_id text NOT NULL,
                player_id text NOT NULL REFERENCES players(player_id) ON DELETE CASCADE,
                reward_key text NOT NULL REFERENCES reward_catalog(reward_key),
                item_key text NOT NULL,
                quantity integer NOT NULL CHECK (quantity > 0),
                verified_at timestamptz NOT NULL DEFAULT now(),
                UNIQUE(provider, provider_event_id)
            );

            CREATE TABLE IF NOT EXISTS inventory_transactions (
                transaction_id bigserial PRIMARY KEY,
                player_id text NOT NULL REFERENCES players(player_id) ON DELETE CASCADE,
                item_key text NOT NULL,
                quantity_delta bigint NOT NULL CHECK (quantity_delta <> 0),
                reason text NOT NULL,
                idempotency_key text NOT NULL,
                metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
                created_at timestamptz NOT NULL DEFAULT now(),
                UNIQUE(player_id, idempotency_key)
            );

            CREATE TABLE IF NOT EXISTS payment_transactions (
                payment_id bigserial PRIMARY KEY,
                player_id text NOT NULL REFERENCES players(player_id) ON DELETE CASCADE,
                provider text NOT NULL,
                provider_payment_id text NOT NULL,
                product_key text NOT NULL,
                status text NOT NULL CHECK (status IN ('pending', 'verified', 'rejected', 'refunded')),
                created_at timestamptz NOT NULL DEFAULT now(),
                verified_at timestamptz,
                UNIQUE(provider, provider_payment_id)
            );

            CREATE TABLE IF NOT EXISTS platform_payment_events (
                event_id bigserial PRIMARY KEY,
                provider text NOT NULL,
                provider_event_id text NOT NULL,
                payment_id bigint NOT NULL REFERENCES payment_transactions(payment_id),
                payload_hash bytea NOT NULL,
                received_at timestamptz NOT NULL DEFAULT now(),
                UNIQUE(provider, provider_event_id)
            );

            INSERT INTO reward_catalog(reward_key, item_key, quantity, source, daily_limit)
            VALUES
                ('ad_jokers_2', 'joker', 2, 'rewarded_ad', 10),
                ('ad_shield_1', 'shield', 1, 'rewarded_ad', 10),
                ('ad_anti_bad_1', 'anti_bad', 1, 'rewarded_ad', 10)
            ON CONFLICT (reward_key) DO NOTHING;
            """, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EconomyItem>> GetInventoryAsync(string playerId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await EnsurePlayerAsync(connection, playerId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT item_key, quantity FROM player_inventory
            WHERE player_id = @player ORDER BY item_key
            """, connection);
        command.Parameters.AddWithValue("player", playerId);
        var items = new List<EconomyItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            items.Add(new EconomyItem(reader.GetString(0), reader.GetString(0), reader.GetInt64(1)));
        return items;
    }

    public async Task<IReadOnlyList<EconomyReward>> GetRewardCatalogAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT reward_key, item_key, quantity, source, enabled
            FROM reward_catalog WHERE enabled = true ORDER BY reward_key
            """, connection);
        var rewards = new List<EconomyReward>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            rewards.Add(new EconomyReward(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3), reader.GetBoolean(4)));
        return rewards;
    }

    /// <summary>Call only after a trusted ad-provider server callback/SSV has been verified.</summary>
    public async Task<bool> GrantVerifiedAdRewardAsync(
        string provider, string providerEventId, string playerId, string rewardKey,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await EnsurePlayerAsync(connection, playerId, cancellationToken, transaction);

        await using var rewardCommand = new NpgsqlCommand("""
            SELECT item_key, quantity, daily_limit FROM reward_catalog
            WHERE reward_key = @reward AND source = 'rewarded_ad' AND enabled = true
            FOR SHARE
            """, connection, transaction);
        rewardCommand.Parameters.AddWithValue("reward", rewardKey);
        string itemKey;
        int quantity;
        int? dailyLimit;
        await using (var reader = await rewardCommand.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                return false;
            itemKey = reader.GetString(0);
            quantity = reader.GetInt32(1);
            dailyLimit = reader.IsDBNull(2) ? null : reader.GetInt32(2);
        }

        // Serialize quota checks per player/reward so concurrent callbacks cannot exceed the daily cap.
        await using (var lockCommand = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))", connection, transaction))
        {
            lockCommand.Parameters.AddWithValue("lock_key", $"{playerId}:{rewardKey}:{DateTime.UtcNow:yyyy-MM-dd}");
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        if (dailyLimit is not null)
        {
            await using var limitCommand = new NpgsqlCommand("""
                SELECT count(*) FROM ad_reward_events
                WHERE player_id = @player AND reward_key = @reward
                  AND verified_at >= date_trunc('day', now() AT TIME ZONE 'UTC') AT TIME ZONE 'UTC'
                """, connection, transaction);
            limitCommand.Parameters.AddWithValue("player", playerId);
            limitCommand.Parameters.AddWithValue("reward", rewardKey);
            if ((long)(await limitCommand.ExecuteScalarAsync(cancellationToken) ?? 0L) >= dailyLimit.Value)
                return false;
        }

        await using var eventCommand = new NpgsqlCommand("""
            INSERT INTO ad_reward_events(provider, provider_event_id, player_id, reward_key, item_key, quantity)
            VALUES (@provider, @event, @player, @reward, @item, @quantity)
            ON CONFLICT(provider, provider_event_id) DO NOTHING
            RETURNING event_id
            """, connection, transaction);
        eventCommand.Parameters.AddWithValue("provider", provider);
        eventCommand.Parameters.AddWithValue("event", providerEventId);
        eventCommand.Parameters.AddWithValue("player", playerId);
        eventCommand.Parameters.AddWithValue("reward", rewardKey);
        eventCommand.Parameters.AddWithValue("item", itemKey);
        eventCommand.Parameters.AddWithValue("quantity", quantity);
        if (await eventCommand.ExecuteScalarAsync(cancellationToken) is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await ApplyInventoryDeltaAsync(connection, transaction, playerId, itemKey, quantity,
            "rewarded_ad", $"{provider}:{providerEventId}", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> SpendItemAsync(
        string playerId, string itemKey, int quantity, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0 || quantity > 1000 || string.IsNullOrWhiteSpace(idempotencyKey))
            return false;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await EnsurePlayerAsync(connection, playerId, cancellationToken, transaction);
        await using var command = new NpgsqlCommand("""
            UPDATE player_inventory SET quantity = quantity - @quantity, updated_at = now()
            WHERE player_id = @player AND item_key = @item AND quantity >= @quantity
            RETURNING quantity
            """, connection, transaction);
        command.Parameters.AddWithValue("quantity", quantity);
        command.Parameters.AddWithValue("player", playerId);
        command.Parameters.AddWithValue("item", itemKey);
        if (await command.ExecuteScalarAsync(cancellationToken) is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
        await using var ledger = new NpgsqlCommand("""
            INSERT INTO inventory_transactions(player_id, item_key, quantity_delta, reason, idempotency_key)
            VALUES (@player, @item, @delta, 'match_spend', @key)
            ON CONFLICT(player_id, idempotency_key) DO NOTHING
            """, connection, transaction);
        ledger.Parameters.AddWithValue("player", playerId);
        ledger.Parameters.AddWithValue("item", itemKey);
        ledger.Parameters.AddWithValue("delta", -quantity);
        ledger.Parameters.AddWithValue("key", idempotencyKey);
        if (await ledger.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static async Task ApplyInventoryDeltaAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string playerId,
        string itemKey, int quantity, string reason, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        await using var inventory = new NpgsqlCommand("""
            INSERT INTO player_inventory(player_id, item_key, quantity)
            VALUES (@player, @item, @quantity)
            ON CONFLICT(player_id, item_key) DO UPDATE
            SET quantity = player_inventory.quantity + EXCLUDED.quantity, updated_at = now()
            """, connection, transaction);
        inventory.Parameters.AddWithValue("player", playerId);
        inventory.Parameters.AddWithValue("item", itemKey);
        inventory.Parameters.AddWithValue("quantity", quantity);
        await inventory.ExecuteNonQueryAsync(cancellationToken);

        await using var ledger = new NpgsqlCommand("""
            INSERT INTO inventory_transactions(player_id, item_key, quantity_delta, reason, idempotency_key)
            VALUES (@player, @item, @delta, @reason, @key)
            """, connection, transaction);
        ledger.Parameters.AddWithValue("player", playerId);
        ledger.Parameters.AddWithValue("item", itemKey);
        ledger.Parameters.AddWithValue("delta", quantity);
        ledger.Parameters.AddWithValue("reason", reason);
        ledger.Parameters.AddWithValue("key", idempotencyKey);
        await ledger.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsurePlayerAsync(
        NpgsqlConnection connection, string playerId, CancellationToken cancellationToken,
        NpgsqlTransaction? transaction = null)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO players(player_id) VALUES (@player) ON CONFLICT(player_id) DO NOTHING
            """, connection, transaction);
        command.Parameters.AddWithValue("player", playerId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
