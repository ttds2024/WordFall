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
    PlayerTokenService tokens)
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
        var subjectHash = Hash(provider + ":" + subject);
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
        var result = await CreateSessionAsync(db, provider, oldSession.Player, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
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
