using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WordFall.Server.Auth;

namespace WordFall.Server.Persistence;

public sealed record PlayerAuthResult(
    string Provider,
    string PlayerId,
    string Name,
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken);

/// <summary>
/// Provider-scoped identity and refresh-session persistence. Each operation opens
/// exactly one provider database through ProviderDbContextFactory.
/// </summary>
public sealed class PlayerAuthService(
    ProviderDbContextFactory databases,
    PlayerTokenService tokens,
    IConfiguration configuration)
{
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);

    public async Task<PlayerAuthResult> AuthenticateExternalAsync(
        string provider, string subject, string? displayName, CancellationToken cancellationToken,
        string? avatarUrl = null)
    {
        if (provider is not (PlayerProviders.Vk or PlayerProviders.Yandex))
            throw new ArgumentOutOfRangeException(nameof(provider), "External authentication supports VK and Yandex only.");
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 512)
            throw new ArgumentException("A verified provider subject is required.", nameof(subject));

        var subjectHash = Hash(subject);
        const int maxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await AuthenticateExternalAttemptAsync(
                    provider, subjectHash, displayName, avatarUrl, cancellationToken);
            }
            catch (DbUpdateException exception) when (
                attempt < maxAttempts && IsExternalIdentityConflict(exception))
            {
                // Two first-time logins for the same provider account can both observe
                // no identity. The unique index selects the winner; retry the complete
                // operation with a fresh DbContext so the loser reuses that player.
                var delayMs = 10 * attempt + Random.Shared.Next(0, 20);
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken);
            }
        }
    }

    private async Task<PlayerAuthResult> AuthenticateExternalAttemptAsync(
        string provider, string subjectHash, string? displayName, string? avatarUrl,
        CancellationToken cancellationToken)
    {
        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var identity = await db.ExternalIdentities
            .Include(x => x.Player)
            .SingleOrDefaultAsync(x => x.ProviderSubjectHash == subjectHash, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var safeAvatarUrl = CleanAvatarUrl(provider, avatarUrl);
        PlayerEntity player;
        if (identity is null)
        {
            player = new PlayerEntity
            {
                PlayerId = Guid.NewGuid().ToString("N"),
                DisplayName = CleanDisplayName(displayName),
                AvatarUrl = safeAvatarUrl,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Players.Add(player);
            db.ExternalIdentities.Add(new ExternalIdentityEntity
            {
                ProviderSubjectHash = subjectHash,
                PlayerId = player.PlayerId,
                CreatedAtUtc = now,
                Player = player
            });
        }
        else
        {
            // Serialize VK starter-pack backfill per player. Without this row lock,
            // simultaneous logins can both observe missing ledger keys and race to
            // insert the same wallet/inventory records.
            player = await db.Players
                .FromSqlInterpolated($"SELECT * FROM players WHERE player_id = {identity.PlayerId} FOR UPDATE")
                .SingleAsync(cancellationToken);
            player.DisplayName = CleanDisplayName(displayName, player.DisplayName);
            if (safeAvatarUrl is not null) player.AvatarUrl = safeAvatarUrl;
            player.UpdatedAtUtc = now;
        }

        if (provider == PlayerProviders.Vk)
            await EnsureVkStarterPackAsync(db, player, now, cancellationToken);

        var result = await CreateSessionAsync(db, provider, player, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static bool IsExternalIdentityConflict(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres &&
                postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                postgres.ConstraintName == "ix_player_identities_provider_subject_hash")
                return true;
        }

        return false;
    }

    public async Task<PlayerAuthResult> CreateGuestAsync(string? displayName, CancellationToken cancellationToken)
    {
        const string provider = PlayerProviders.Guest;
        await using var db = databases.Create(provider);
        var now = DateTimeOffset.UtcNow;
        var player = new PlayerEntity
        {
            PlayerId = Guid.NewGuid().ToString("N"),
            DisplayName = CleanDisplayName(displayName),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Players.Add(player);

        // A single SaveChangesAsync is already atomic for relational providers.
        // Avoid opening an explicit transaction around this one save on every Guest login.
        return await CreateSessionAsync(db, provider, player, cancellationToken);
    }

    /// <summary>Updates only the authenticated player's provider-hosted profile picture.</summary>
    public async Task<bool> UpdateAvatarAsync(
        string provider, string playerId, string? avatarUrl,
        CancellationToken cancellationToken = default)
    {
        var safeAvatarUrl = CleanAvatarUrl(provider, avatarUrl);
        if (safeAvatarUrl is null || string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32)
            return false;

        await using var db = databases.Create(provider);
        var player = await db.Players.SingleOrDefaultAsync(
            x => x.PlayerId == playerId, cancellationToken);
        if (player is null) return false;
        if (string.Equals(player.AvatarUrl, safeAvatarUrl, StringComparison.Ordinal)) return true;

        player.AvatarUrl = safeAvatarUrl;
        player.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<PlayerAuthResult?> RefreshAsync(
        string provider, string refreshToken, CancellationToken cancellationToken)
    {
        if (!PlayerProviders.IsSupported(provider) || string.IsNullOrWhiteSpace(refreshToken) ||
            refreshToken.Length > 256)
            return null;

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.ReadCommitted, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var tokenHash = Hash(refreshToken);
        var oldSession = await db.PlayerSessions
            .FromSqlInterpolated($"SELECT * FROM player_sessions WHERE token_hash = {tokenHash} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (oldSession is null || oldSession.RevokedAtUtc is not null || oldSession.ExpiresAtUtc <= now)
            return null;

        var player = await db.Players
            .FromSqlInterpolated($"SELECT * FROM players WHERE player_id = {oldSession.PlayerId} FOR UPDATE")
            .SingleAsync(cancellationToken);
        oldSession.Player = player;
        oldSession.RevokedAtUtc = now;
        if (provider == PlayerProviders.Vk)
            await EnsureVkStarterPackAsync(db, player, now, cancellationToken);
        var result = await CreateSessionAsync(db, provider, player, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// Backfills the one-time VK starter pack for an already authenticated player.
    /// Existing Gems and inventory are preserved; ledger keys make the grant idempotent.
    /// </summary>
    public async Task EnsureVkStarterPackForPlayerAsync(
        string provider, string playerId, CancellationToken cancellationToken = default)
    {
        if (provider != PlayerProviders.Vk) return;
        if (string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32)
            throw new ArgumentException("A valid player ID is required.", nameof(playerId));

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var player = await db.Players
            .FromSqlInterpolated($"SELECT * FROM players WHERE player_id = {playerId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (player is null)
            throw new InvalidOperationException("The authenticated VK player does not exist.");

        await EnsureVkStarterPackAsync(db, player, DateTimeOffset.UtcNow, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task EnsureVkStarterPackAsync(
        ProviderDbContext db, PlayerEntity player, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var gems = configuration.GetValue<long?>("Economy:VkStarterPack:Gems")
            ?? throw new InvalidOperationException("Economy:VkStarterPack:Gems must be configured.");
        var jokers = configuration.GetValue<int?>("Economy:VkStarterPack:Jokers")
            ?? throw new InvalidOperationException("Economy:VkStarterPack:Jokers must be configured.");
        var shields = configuration.GetValue<int?>("Economy:VkStarterPack:Shields")
            ?? throw new InvalidOperationException("Economy:VkStarterPack:Shields must be configured.");
        if (gems is < 0 or > 1_000_000 || jokers is < 0 or > 1000 || shields is < 0 or > 1000)
            throw new InvalidOperationException("VK starter pack values are outside allowed limits.");

        var hasStarterGems = await db.GemLedger.AnyAsync(
            x => x.PlayerId == player.PlayerId && x.IdempotencyKey == "starter:gems", cancellationToken);
        if (!hasStarterGems && gems > 0)
        {
            var wallet = await db.GemWallets.SingleOrDefaultAsync(
                x => x.PlayerId == player.PlayerId, cancellationToken);
            if (wallet is null)
            {
                wallet = new GemWalletEntity { PlayerId = player.PlayerId, UpdatedAtUtc = now };
                db.GemWallets.Add(wallet);
            }
            wallet.Balance = checked(wallet.Balance + gems);
            wallet.UpdatedAtUtc = now;
            db.GemLedger.Add(new GemLedgerEntity
            {
                PlayerId = player.PlayerId, Bucket = "unified", Delta = gems, Reason = "starter_pack",
                Source = "system", ExternalReference = "vk_starter_pack",
                IdempotencyKey = "starter:gems", CreatedAtUtc = now
            });
        }

        await AddStarterItemAsync(db, player.PlayerId, "joker", jokers, now, cancellationToken);
        await AddStarterItemAsync(db, player.PlayerId, "shield", shields, now, cancellationToken);
    }

    private static async Task AddStarterItemAsync(
        ProviderDbContext db, string playerId, string itemKey, int quantity,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (quantity <= 0 || await db.InventoryTransactions.AnyAsync(
            x => x.PlayerId == playerId && x.IdempotencyKey == $"starter:{itemKey}", cancellationToken))
            return;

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
            PlayerId = playerId, ItemKey = itemKey, QuantityDelta = quantity, Reason = "starter_pack",
            IdempotencyKey = $"starter:{itemKey}", CreatedAtUtc = now
        });
    }

    private async Task<PlayerAuthResult> CreateSessionAsync(
        ProviderDbContext db, string provider, PlayerEntity player, CancellationToken cancellationToken)
    {
        var access = tokens.Issue(provider, player.PlayerId, player.DisplayName);
        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow;
        db.PlayerSessions.Add(new PlayerSessionEntity
        {
            Id = Guid.NewGuid(),
            TokenHash = Hash(refresh),
            PlayerId = player.PlayerId,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.Add(RefreshLifetime),
            Player = player
        });
        await db.SaveChangesAsync(cancellationToken);
        return new PlayerAuthResult(
            provider, player.PlayerId, player.DisplayName, access.AccessToken,
            access.ExpiresAtUtc, refresh);
    }

    private static string? CleanAvatarUrl(string provider, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048 ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo))
            return null;

        var host = uri.IdnHost.ToLowerInvariant();
        var trustedHost = provider switch
        {
            PlayerProviders.Vk => host == "vk.com" || host.EndsWith(".vk.com", StringComparison.Ordinal) ||
                host == "userapi.com" || host.EndsWith(".userapi.com", StringComparison.Ordinal),
            PlayerProviders.Yandex => host == "avatars.yandex.net",
            _ => false
        };
        return trustedHost ? uri.AbsoluteUri : null;
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string CleanDisplayName(string? value, string fallback = "Player")
    {
        var clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > 64) clean = clean[..64];
        return string.IsNullOrWhiteSpace(clean) ? fallback : clean;
    }
}
