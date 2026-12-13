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
