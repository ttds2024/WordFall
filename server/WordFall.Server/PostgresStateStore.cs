using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace WordFall.Server;

/// <summary>PostgreSQL-backed durable state with one JSONB document per domain store.</summary>
public sealed class PostgresStateStore
{
    private readonly NpgsqlDataSource dataSource;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public PostgresStateStore(string connectionString) => dataSource = NpgsqlDataSource.Create(connectionString);

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS wordfall_state (
                state_key text PRIMARY KEY,
                payload jsonb NOT NULL,
                updated_at timestamptz NOT NULL DEFAULT now()
            )
            """, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public T Load<T>(string key, string? legacyPath, Func<T> create)
    {
        using var connection = dataSource.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = new NpgsqlCommand(
            "SELECT payload::text FROM wordfall_state WHERE state_key = @key FOR UPDATE",
            connection, transaction);
        command.Parameters.AddWithValue("key", key);
        var payload = command.ExecuteScalar();
        if (payload is string json)
        {
            transaction.Commit();
            return JsonSerializer.Deserialize<T>(json, Json) ?? create();
        }

        var state = create();
        if (!string.IsNullOrWhiteSpace(legacyPath) && File.Exists(legacyPath))
        {
            try { state = JsonSerializer.Deserialize<T>(File.ReadAllText(legacyPath), Json) ?? create(); }
            catch (JsonException)
            {
                throw new InvalidOperationException($"Legacy data file '{legacyPath}' is not valid JSON; it was not modified.");
            }
        }

        using var insert = new NpgsqlCommand("""
            INSERT INTO wordfall_state(state_key, payload)
            VALUES (@key, @payload::jsonb)
            ON CONFLICT (state_key) DO NOTHING
            """, connection, transaction);
        insert.Parameters.AddWithValue("key", key);
        insert.Parameters.AddWithValue("payload", NpgsqlDbType.Text, JsonSerializer.Serialize(state, Json));
        insert.ExecuteNonQuery();
        transaction.Commit();
        return state;
    }


    /// <summary>
    /// Creates a new version of a state document from an older document exactly once.
    /// The transform can deliberately discard obsolete/test data while retaining identity data.
    /// </summary>
    public T LoadMigrating<T>(
        string newKey, string oldKey, string? legacyPath, Func<T> create, Func<T, T> transform,
        bool deleteOldDocument = false)
    {
        using var connection = dataSource.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var advisory = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, transaction))
        {
            advisory.Parameters.AddWithValue("key", newKey);
            advisory.ExecuteNonQuery();
        }

        string? ReadDocument(string key)
        {
            using var read = new NpgsqlCommand(
                "SELECT payload::text FROM wordfall_state WHERE state_key = @key FOR UPDATE",
                connection, transaction);
            read.Parameters.AddWithValue("key", key);
            return read.ExecuteScalar() as string;
        }

        var current = ReadDocument(newKey);
        if (current is not null)
        {
            transaction.Commit();
            return JsonSerializer.Deserialize<T>(current, Json) ?? create();
        }

        var previous = ReadDocument(oldKey);
        var state = previous is not null
            ? JsonSerializer.Deserialize<T>(previous, Json) ?? create()
            : create();

        if (previous is null && !string.IsNullOrWhiteSpace(legacyPath) && File.Exists(legacyPath))
        {
            try { state = JsonSerializer.Deserialize<T>(File.ReadAllText(legacyPath), Json) ?? create(); }
            catch (JsonException)
            {
                throw new InvalidOperationException($"Legacy data file '{legacyPath}' is not valid JSON; it was not modified.");
            }
        }

        state = transform(state);
        using (var insert = new NpgsqlCommand("""
            INSERT INTO wordfall_state(state_key, payload)
            VALUES (@key, @payload::jsonb)
            ON CONFLICT (state_key) DO NOTHING
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("key", newKey);
            insert.Parameters.AddWithValue("payload", NpgsqlDbType.Text, JsonSerializer.Serialize(state, Json));
            insert.ExecuteNonQuery();
        }

        if (deleteOldDocument && previous is not null)
        {
            using var delete = new NpgsqlCommand(
                "DELETE FROM wordfall_state WHERE state_key = @key", connection, transaction);
            delete.Parameters.AddWithValue("key", oldKey);
            delete.ExecuteNonQuery();
        }

        transaction.Commit();
        return state;
    }

    public void Save<T>(string key, T state)
    {
        using var connection = dataSource.OpenConnection();
        using var command = new NpgsqlCommand("""
            INSERT INTO wordfall_state(state_key, payload, updated_at)
            VALUES (@key, @payload::jsonb, now())
            ON CONFLICT (state_key) DO UPDATE
            SET payload = EXCLUDED.payload, updated_at = now()
            """, connection);
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Text, JsonSerializer.Serialize(state, Json));
        command.ExecuteNonQuery();
    }

    public ValueTask DisposeAsync() => dataSource.DisposeAsync();
}
