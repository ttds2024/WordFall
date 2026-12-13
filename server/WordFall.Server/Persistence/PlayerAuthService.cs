using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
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
        string provider, string subject, string? displayName, CancellationToken cancellationToken)
    {
        if (provider is not (PlayerProviders.Vk or PlayerProviders.Yandex))
            throw new ArgumentOutOfRangeException(nameof(provider), "External authentication supports VK and Yandex only.");
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 512)
            throw new ArgumentException("A verified provider subject is required.", nameof(subject));

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var subjectHash = Hash(subject);
        var identity = await db.ExternalIdentities
            .Include(x => x.Player)
            .SingleOrDefaultAsync(x => x.ProviderSubjectHash == subjectHash, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        PlayerEntity player;
        if (identity is null)
        {
            player = new PlayerEntity
            {
                PlayerId = Guid.NewGuid().ToString("N"),
                DisplayName = CleanDisplayName(displayName),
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
            player = identity.Player;
            player.DisplayName = CleanDisplayName(displayName, player.DisplayName);
            player.UpdatedAtUtc = now;
        }

        if (provider == PlayerProviders.Vk)
            await EnsureVkStarterPackAsync(db, player, now, cancellationToken);

        var result = await CreateSessionAsync(db, provider, player, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<PlayerAuthResult> CreateGuestAsync(string? displayName, CancellationToken cancellationToken)
    {
        const string provider = PlayerProviders.Guest;
        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var player = new PlayerEntity
        {
            PlayerId = Guid.NewGuid().ToString("N"),
            DisplayName = CleanDisplayName(displayName),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Players.Add(player);
        var result = await CreateSessionAsync(db, provider, player, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<PlayerAuthResult?> RefreshAsync(
        string provider, string refreshToken, CancellationToken cancellationToken)
    {
        if (!PlayerProviders.IsSupported(provider) || string.IsNullOrWhiteSpace(refreshToken) ||
            refreshToken.Length > 256)
            return null;

        await using var db = databases.Create(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var oldSession = await db.PlayerSessions
            .Include(x => x.Player)
            .SingleOrDefaultAsync(x => x.TokenHash == Hash(refreshToken), cancellationToken);
        if (oldSession is null || oldSession.RevokedAtUtc is not null || oldSession.ExpiresAtUtc <= now)
            return null;

        oldSession.RevokedAtUtc = now;
        if (provider == PlayerProviders.Vk)
            await EnsureVkStarterPackAsync(db, oldSession.Player, now, cancellationToken);
        var result = await CreateSessionAsync(db, provider, oldSession.Player, cancellationToken);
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
        var player = await db.Players.SingleOrDefaultAsync(
            x => x.PlayerId == playerId, cancellationToken);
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

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string CleanDisplayName(string? value, string fallback = "Player")
    {
        var clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > 64) clean = clean[..64];
        return string.IsNullOrWhiteSpace(clean) ? fallback : clean;
    }
}
