using System.Data;
using Microsoft.EntityFrameworkCore;
using WordFall.Server.Auth;
namespace WordFall.Server.Persistence;
/// <summary>Maps provider-local players to a stable account without moving gameplay records.</summary>
public sealed class AccountPlayerLinkService(AccountDbContextFactory databases)
{
    public async Task<Guid> EnsureAccountAsync(string provider, string playerId, CancellationToken ct)
    {
        Validate(provider, playerId);
        await using var db = databases.Create();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var existing = await db.PlayerLinks.SingleOrDefaultAsync(x => x.Provider == provider && x.PlayerId == playerId, ct);
        if (existing is not null) { await tx.CommitAsync(ct); return existing.AccountId; }
        var account = new WordFallAccountEntity { AccountId = Guid.NewGuid(), CreatedAtUtc = DateTimeOffset.UtcNow };
        db.Accounts.Add(account);
        db.PlayerLinks.Add(new AccountPlayerLinkEntity {
            Provider = provider, PlayerId = playerId, AccountId = account.AccountId,
            LinkedAtUtc = DateTimeOffset.UtcNow, Account = account
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return account.AccountId;
    }

    /// <summary>
    /// Links two independently authenticated players. The primary account ID is retained.
    /// This operation is safe before central wallet/inventory tables exist; once those tables
    /// are added, their balances and ledger rows must be merged in this transaction first.
    /// </summary>
    public async Task<Guid> LinkPlayersAsync(string primaryProvider, string primaryPlayerId,
        string secondaryProvider, string secondaryPlayerId, CancellationToken ct)
    {
        Validate(primaryProvider, primaryPlayerId);
        Validate(secondaryProvider, secondaryPlayerId);
        if (primaryProvider == secondaryProvider)
            throw new ArgumentException("Account linking requires two different providers.");
        await using var db = databases.Create();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var primary = await FindOrCreateAsync(db, primaryProvider, primaryPlayerId, ct);
        var secondary = await FindOrCreateAsync(db, secondaryProvider, secondaryPlayerId, ct);
        if (primary.AccountId == secondary.AccountId) { await tx.CommitAsync(ct); return primary.AccountId; }
        var links = await db.PlayerLinks.Where(x => x.AccountId == secondary.AccountId).ToListAsync(ct);
        foreach (var link in links) link.AccountId = primary.AccountId;
        var oldAccount = await db.Accounts.SingleAsync(x => x.AccountId == secondary.AccountId, ct);
        db.Accounts.Remove(oldAccount);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return primary.AccountId;
    }

    private static async Task<AccountPlayerLinkEntity> FindOrCreateAsync(AccountDbContext db,
        string provider, string playerId, CancellationToken ct)
    {
        var link = await db.PlayerLinks.SingleOrDefaultAsync(x => x.Provider == provider && x.PlayerId == playerId, ct);
        if (link is not null) return link;
        var account = new WordFallAccountEntity { AccountId = Guid.NewGuid(), CreatedAtUtc = DateTimeOffset.UtcNow };
        link = new AccountPlayerLinkEntity { Provider = provider, PlayerId = playerId,
            AccountId = account.AccountId, LinkedAtUtc = DateTimeOffset.UtcNow, Account = account };
        db.Accounts.Add(account);
        db.PlayerLinks.Add(link);
        await db.SaveChangesAsync(ct);
        return link;
    }

    private static void Validate(string provider, string playerId)
    {
        if (!PlayerProviders.IsSupported(provider)) throw new ArgumentOutOfRangeException(nameof(provider));
        if (string.IsNullOrWhiteSpace(playerId) || playerId.Length > 32)
            throw new ArgumentException("A provider-local PlayerId is required.", nameof(playerId));
    }
}