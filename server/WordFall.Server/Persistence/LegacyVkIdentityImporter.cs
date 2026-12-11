using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WordFall.Server;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

public sealed record LegacyVkImportReport(int MappingsFound, int PlayersCreated, int MappingsCreated, int RatingsCreated);

/// <summary>
/// One-shot, idempotent importer from the legacy wordfall_state ratings document into wordfall_vk.
/// It never deletes or modifies the source database and aborts on conflicting identity/rating rows.
/// </summary>
public static class LegacyVkIdentityImporter
{
    private const string InitialMigration = "202612110001_InitialProviderSchema";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<LegacyVkImportReport> ImportAsync(
        string legacyConnectionString, string vkConnectionString,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(legacyConnectionString))
            throw new ArgumentException("Legacy source connection string is required.", nameof(legacyConnectionString));
        if (string.IsNullOrWhiteSpace(vkConnectionString))
            throw new ArgumentException("VK destination connection string is required.", nameof(vkConnectionString));

        var legacy = await ReadLegacyRatingsAsync(legacyConnectionString, cancellationToken);
        var options = new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql(vkConnectionString).Options;
        await using var db = new ProviderDbContext(options);

        var applied = await db.Database.GetAppliedMigrationsAsync(cancellationToken);
        if (!applied.Contains(InitialMigration, StringComparer.Ordinal))
            throw new InvalidOperationException(
                $"VK database must have migration {InitialMigration} applied before importing identities.");

        await using var transaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);

        var playersCreated = 0;
        var mappingsCreated = 0;
        var ratingsCreated = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var (vkSubject, playerId) in legacy.VkAccounts.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(vkSubject) || vkSubject.Length > 512 ||
                string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32)
                throw new InvalidOperationException("Legacy VK mapping contains an invalid subject or PlayerId.");

            var subjectHash = HashSubject(vkSubject);
            var identity = await db.ExternalIdentities.SingleOrDefaultAsync(
                x => x.ProviderSubjectHash == subjectHash, cancellationToken);
            if (identity is not null && identity.PlayerId != playerId)
                throw new InvalidOperationException(
                    $"VK subject hash {subjectHash} already maps to PlayerId {identity.PlayerId}, not legacy PlayerId {playerId}.");

            var player = await db.Players.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken);
            if (player is null)
            {
                var name = legacy.Players.TryGetValue(playerId, out var oldPlayer)
                    ? CleanName(oldPlayer.Name)
                    : "Player";
                player = new PlayerEntity
                {
                    PlayerId = playerId,
                    DisplayName = name,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                db.Players.Add(player);
                playersCreated++;
            }

            if (identity is null)
            {
                db.ExternalIdentities.Add(new ExternalIdentityEntity
                {
                    ProviderSubjectHash = subjectHash,
                    PlayerId = playerId,
                    CreatedAtUtc = now,
                    Player = player
                });
                mappingsCreated++;
            }

            foreach (var (language, players) in legacy.LanguagePlayers)
            {
                if (!Tiles.IsLanguage(language) || !players.TryGetValue(playerId, out var oldRating))
                    continue;

                var rating = await db.PlayerRatings.SingleOrDefaultAsync(
                    x => x.PlayerId == playerId && x.Language == language, cancellationToken);
                if (rating is null)
                {
                    db.PlayerRatings.Add(new PlayerRatingEntity
                    {
                        PlayerId = playerId,
                        Language = language,
                        DisplayName = CleanName(oldRating.Name),
                        Rating = oldRating.Rating,
                        Wins = oldRating.Wins,
                        Losses = oldRating.Losses,
                        Draws = oldRating.Draws
                    });
                    ratingsCreated++;
                }
                else if (rating.Rating != oldRating.Rating || rating.Wins != oldRating.Wins ||
                         rating.Losses != oldRating.Losses || rating.Draws != oldRating.Draws)
                {
                    throw new InvalidOperationException(
                        $"VK rating conflict for PlayerId {playerId}, language {language}; refusing to overwrite destination data.");
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new LegacyVkImportReport(legacy.VkAccounts.Count, playersCreated, mappingsCreated, ratingsCreated);
    }

    private static async Task<LegacyRatingState> ReadLegacyRatingsAsync(
        string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using (var exists = new NpgsqlCommand("SELECT to_regclass('public.wordfall_state') IS NOT NULL", connection))
        {
            if (await exists.ExecuteScalarAsync(cancellationToken) is not true)
                throw new InvalidOperationException("Legacy source database has no public.wordfall_state table.");
        }

        const string sql = """
            SELECT payload::text
            FROM public.wordfall_state
            WHERE state_key IN ('ratings-v2', 'ratings')
            ORDER BY CASE state_key WHEN 'ratings-v2' THEN 0 ELSE 1 END
            LIMIT 1
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        var payload = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (payload is null)
            throw new InvalidOperationException("Legacy wordfall_state has neither ratings-v2 nor ratings document.");

        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        if (!TryGetProperty(root, "vkAccounts", out var accounts) || accounts.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Legacy ratings document has no vkAccounts object; refusing an ambiguous import.");

        var state = JsonSerializer.Deserialize<LegacyRatingState>(payload, JsonOptions)
            ?? throw new InvalidOperationException("Legacy ratings document could not be deserialized.");
        return state;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static string HashSubject(string subject) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject)));

    private static string CleanName(string? value)
    {
        var clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > 64) clean = clean[..64];
        return string.IsNullOrWhiteSpace(clean) ? "Player" : clean;
    }
}
