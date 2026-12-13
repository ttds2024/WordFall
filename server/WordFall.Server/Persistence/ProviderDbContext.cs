using Microsoft.EntityFrameworkCore;

namespace WordFall.Server.Persistence;

/// <summary>One relational schema deployed independently to the VK, Yandex and Guest databases.</summary>
public sealed class ProviderDbContext(DbContextOptions<ProviderDbContext> options) : DbContext(options)
{
    public DbSet<PlayerEntity> Players => Set<PlayerEntity>();
    public DbSet<ExternalIdentityEntity> ExternalIdentities => Set<ExternalIdentityEntity>();
    public DbSet<PlayerSessionEntity> PlayerSessions => Set<PlayerSessionEntity>();
    public DbSet<PlayerRatingEntity> PlayerRatings => Set<PlayerRatingEntity>();
    public DbSet<CompletedMatchEntity> CompletedMatches => Set<CompletedMatchEntity>();
    public DbSet<DailyChallengeScoreEntity> DailyChallengeScores => Set<DailyChallengeScoreEntity>();
    public DbSet<PlayerWalletEntity> PlayerWallets => Set<PlayerWalletEntity>();
    public DbSet<GemWalletEntity> GemWallets => Set<GemWalletEntity>();
    public DbSet<GemLedgerEntity> GemLedger => Set<GemLedgerEntity>();
    public DbSet<PlayerInventoryEntity> PlayerInventory => Set<PlayerInventoryEntity>();
    public DbSet<RewardCatalogEntity> RewardCatalog => Set<RewardCatalogEntity>();
    public DbSet<AdRewardEventEntity> AdRewardEvents => Set<AdRewardEventEntity>();
    public DbSet<InventoryTransactionEntity> InventoryTransactions => Set<InventoryTransactionEntity>();
    public DbSet<PaymentTransactionEntity> PaymentTransactions => Set<PaymentTransactionEntity>();
    public DbSet<PlatformPaymentEventEntity> PlatformPaymentEvents => Set<PlatformPaymentEventEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => ConfigureModel(modelBuilder);

    internal static void ConfigureModel(ModelBuilder m)
    {
        m.Entity<PlayerEntity>(e =>
        {
            e.ToTable("players");
            e.HasKey(x => x.PlayerId).HasName("players_pkey");
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(64).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
        });

        m.Entity<ExternalIdentityEntity>(e =>
        {
            e.ToTable("player_identities");
            e.HasKey(x => x.Id).HasName("player_identities_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(x => x.ProviderSubjectHash).HasColumnName("provider_subject_hash").HasMaxLength(64).IsRequired();
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            e.HasIndex(x => x.ProviderSubjectHash).IsUnique().HasDatabaseName("ix_player_identities_provider_subject_hash");
            e.HasIndex(x => x.PlayerId).HasDatabaseName("IX_player_identities_player_id");
            e.HasOne(x => x.Player).WithMany(x => x.Identities).HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("player_identities_player_id_fkey");
        });

        m.Entity<PlayerSessionEntity>(e =>
        {
            e.ToTable("player_sessions");
            e.HasKey(x => x.Id).HasName("player_sessions_pkey");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            e.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc").IsRequired();
            e.Property(x => x.RevokedAtUtc).HasColumnName("revoked_at_utc");
            e.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("ix_player_sessions_token_hash");
            e.HasIndex(x => new { x.PlayerId, x.ExpiresAtUtc }).HasDatabaseName("ix_player_sessions_player_id_expires_at_utc");
            e.HasOne(x => x.Player).WithMany(x => x.Sessions).HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("player_sessions_player_id_fkey");
        });

        m.Entity<PlayerRatingEntity>(e =>
        {
            e.ToTable("player_ratings");
            e.HasKey(x => new { x.PlayerId, x.Language }).HasName("player_ratings_pkey");
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
            e.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(64).IsRequired();
            e.Property(x => x.Rating).HasColumnName("rating").HasDefaultValue(1500);
            e.Property(x => x.Wins).HasColumnName("wins").HasDefaultValue(0);
            e.Property(x => x.Losses).HasColumnName("losses").HasDefaultValue(0);
            e.Property(x => x.Draws).HasColumnName("draws").HasDefaultValue(0);
            e.HasIndex(x => new { x.Language, x.Rating }).IsDescending(false, true).HasDatabaseName("ix_player_ratings_language_rating");
            e.HasOne(x => x.Player).WithMany(x => x.Ratings).HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("player_ratings_player_id_fkey");
        });

        m.Entity<CompletedMatchEntity>(e =>
        {
            e.ToTable("completed_matches", table => table.HasCheckConstraint(
                "ck_completed_matches_winner_seat", "winner_seat IN (-1, 0, 1)"));
            e.HasKey(x => x.MatchId).HasName("completed_matches_pkey");
            e.Property(x => x.MatchId).HasColumnName("match_id").HasMaxLength(64);
            e.Property(x => x.Language).HasColumnName("language").HasMaxLength(2).IsRequired();
            e.Property(x => x.FirstPlayerId).HasColumnName("first_player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.SecondPlayerId).HasColumnName("second_player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.WinnerSeat).HasColumnName("winner_seat");
            e.Property(x => x.CompletedAtUtc).HasColumnName("completed_at_utc");
            e.HasIndex(x => x.FirstPlayerId).HasDatabaseName("IX_completed_matches_first_player_id");
            e.HasIndex(x => x.SecondPlayerId).HasDatabaseName("IX_completed_matches_second_player_id");
            e.HasOne(x => x.FirstPlayer).WithMany().HasForeignKey(x => x.FirstPlayerId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("completed_matches_first_player_id_fkey");
            e.HasOne(x => x.SecondPlayer).WithMany().HasForeignKey(x => x.SecondPlayerId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("completed_matches_second_player_id_fkey");
        });

        m.Entity<DailyChallengeScoreEntity>(e =>
        {
            e.ToTable("daily_challenge_scores", table => table.HasCheckConstraint(
                "ck_daily_challenge_scores_score", "score >= 0"));
            e.HasKey(x => new { x.ChallengeDate, x.Language, x.PlayerId }).HasName("daily_challenge_scores_pkey");
            e.Property(x => x.ChallengeDate).HasColumnName("challenge_date").HasMaxLength(10);
            e.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(64).IsRequired();
            e.Property(x => x.Score).HasColumnName("score");
            e.Property(x => x.SubmittedAtUtc).HasColumnName("submitted_at_utc");
            e.HasIndex(x => new { x.ChallengeDate, x.Language, x.Score })
                .IsDescending(false, false, true).HasDatabaseName("ix_daily_challenge_scores_date_language_score");
            e.HasIndex(x => x.PlayerId).HasDatabaseName("IX_daily_challenge_scores_player_id");
            e.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("daily_challenge_scores_player_id_fkey");
        });

        m.Entity<GemWalletEntity>(e =>
        {
            e.ToTable("gem_wallets", table =>
            {
                table.HasCheckConstraint("ck_gem_wallets_purchased_balance", "purchased_balance >= 0");
                table.HasCheckConstraint("ck_gem_wallets_free_balance", "free_balance >= 0 AND free_balance <= 500");
            });
            e.HasKey(x => x.PlayerId).HasName("gem_wallets_pkey");
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.PurchasedBalance).HasColumnName("purchased_balance").HasDefaultValue(0L);
            e.Property(x => x.FreeBalance).HasColumnName("free_balance").HasDefaultValue(0L);
            e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
            e.HasOne(x => x.Player).WithOne().HasForeignKey<GemWalletEntity>(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("gem_wallets_player_id_fkey");
        });

        m.Entity<GemLedgerEntity>(e =>
        {
            e.ToTable("gem_ledger", table => table.HasCheckConstraint("ck_gem_ledger_delta", "delta <> 0"));
            e.HasKey(x => x.Id).HasName("gem_ledger_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.Bucket).HasColumnName("bucket").HasMaxLength(16).IsRequired();
            e.Property(x => x.Delta).HasColumnName("delta");
            e.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(32).IsRequired();
            e.Property(x => x.Source).HasColumnName("source").HasMaxLength(32).IsRequired();
            e.Property(x => x.ExternalReference).HasColumnName("external_reference").HasMaxLength(128);
            e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            e.HasIndex(x => new { x.PlayerId, x.IdempotencyKey }).IsUnique()
                .HasDatabaseName("ix_gem_ledger_player_idempotency");
            e.HasIndex(x => new { x.PlayerId, x.CreatedAtUtc })
                .HasDatabaseName("ix_gem_ledger_player_created");
            e.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("gem_ledger_player_id_fkey");
        });

        m.Entity<PlayerWalletEntity>(e =>
        {
            e.ToTable("player_wallets", table => table.HasCheckConstraint("ck_player_wallets_balance", "balance >= 0"));
            e.HasKey(x => x.PlayerId).HasName("player_wallets_pkey");
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasMaxLength(8).IsRequired();
            e.Property(x => x.Balance).HasColumnName("balance").HasDefaultValue(0L);
            e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            e.HasOne(x => x.Player).WithOne(x => x.Wallet).HasForeignKey<PlayerWalletEntity>(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("player_wallets_player_id_fkey");
        });

        m.Entity<PlayerInventoryEntity>(e =>
        {
            e.ToTable("player_inventory", table => table.HasCheckConstraint("ck_player_inventory_quantity", "quantity >= 0"));
            e.HasKey(x => new { x.PlayerId, x.ItemKey }).HasName("player_inventory_pkey");
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.ItemKey).HasColumnName("item_key").HasMaxLength(64).IsRequired();
            e.Property(x => x.Quantity).HasColumnName("quantity").HasDefaultValue(0L);
            e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            e.HasOne(x => x.Player).WithMany(x => x.Inventory).HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("player_inventory_player_id_fkey");
        });

        m.Entity<RewardCatalogEntity>(e =>
        {
            e.ToTable("reward_catalog", table => {
                table.HasCheckConstraint("ck_reward_catalog_quantity", "quantity > 0");
                table.HasCheckConstraint("ck_reward_catalog_source", "source IN ('rewarded_ad', 'game_reward', 'currency')");
                table.HasCheckConstraint("ck_reward_catalog_daily_limit", "daily_limit IS NULL OR daily_limit > 0");
            });
            e.HasKey(x => x.RewardKey).HasName("reward_catalog_pkey");
            e.Property(x => x.RewardKey).HasColumnName("reward_key").HasMaxLength(64).IsRequired();
            e.Property(x => x.ItemKey).HasColumnName("item_key").HasMaxLength(64).IsRequired();
            e.Property(x => x.Quantity).HasColumnName("quantity");
            e.Property(x => x.Source).HasColumnName("source").HasMaxLength(24).IsRequired();
            e.Property(x => x.Enabled).HasColumnName("enabled").HasDefaultValue(true);
            e.Property(x => x.DailyLimit).HasColumnName("daily_limit");
        });

        m.Entity<AdRewardEventEntity>(e =>
        {
            e.ToTable("ad_reward_events", table => table.HasCheckConstraint("ck_ad_reward_events_quantity", "quantity > 0"));
            e.HasKey(x => x.EventId).HasName("ad_reward_events_pkey");
            e.Property(x => x.EventId).HasColumnName("event_id").ValueGeneratedOnAdd();
            e.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(32).IsRequired();
            e.Property(x => x.ProviderEventId).HasColumnName("provider_event_id").HasMaxLength(128).IsRequired();
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.RewardKey).HasColumnName("reward_key").HasMaxLength(64).IsRequired();
            e.Property(x => x.ItemKey).HasColumnName("item_key").HasMaxLength(64).IsRequired();
            e.Property(x => x.Quantity).HasColumnName("quantity");
            e.Property(x => x.VerifiedAtUtc).HasColumnName("verified_at_utc");
            e.HasIndex(x => new { x.Provider, x.ProviderEventId }).IsUnique().HasDatabaseName("ix_ad_reward_events_provider_event");
            e.HasIndex(x => x.PlayerId).HasDatabaseName("IX_ad_reward_events_player_id");
            e.HasIndex(x => x.RewardKey).HasDatabaseName("IX_ad_reward_events_reward_key");
            e.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ad_reward_events_player_id_fkey");
            e.HasOne(x => x.Reward).WithMany().HasForeignKey(x => x.RewardKey)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("ad_reward_events_reward_key_fkey");
        });

        m.Entity<InventoryTransactionEntity>(e =>
        {
            e.ToTable("inventory_transactions", table => table.HasCheckConstraint(
                "ck_inventory_transactions_quantity_delta", "quantity_delta <> 0"));
            e.HasKey(x => x.TransactionId).HasName("inventory_transactions_pkey");
            e.Property(x => x.TransactionId).HasColumnName("transaction_id").ValueGeneratedOnAdd();
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.ItemKey).HasColumnName("item_key").HasMaxLength(64).IsRequired();
            e.Property(x => x.QuantityDelta).HasColumnName("quantity_delta");
            e.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(32).IsRequired();
            e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128).IsRequired();
            e.Property(x => x.Metadata).HasColumnName("metadata").HasColumnType("jsonb").IsRequired().HasDefaultValueSql("'{}'::jsonb");
            e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
            e.HasIndex(x => new { x.PlayerId, x.IdempotencyKey }).IsUnique().HasDatabaseName("ix_inventory_transactions_player_idempotency");
            e.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("inventory_transactions_player_id_fkey");
        });

        m.Entity<PaymentTransactionEntity>(e =>
        {
            e.ToTable("payment_transactions", table => table.HasCheckConstraint(
                "ck_payment_transactions_status", "status IN ('pending', 'verified', 'rejected', 'refunded')"));
            e.HasKey(x => x.PaymentId).HasName("payment_transactions_pkey");
            e.Property(x => x.PaymentId).HasColumnName("payment_id").ValueGeneratedOnAdd();
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(32).IsRequired();
            e.Property(x => x.ProviderPaymentId).HasColumnName("provider_payment_id").HasMaxLength(128).IsRequired();
            e.Property(x => x.ProductKey).HasColumnName("product_key").HasMaxLength(64).IsRequired();
            e.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).IsRequired().HasDefaultValue("pending");
            e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
            e.Property(x => x.VerifiedAtUtc).HasColumnName("verified_at_utc");
            e.HasIndex(x => new { x.Provider, x.ProviderPaymentId }).IsUnique().HasDatabaseName("ix_payment_transactions_provider_payment");
            e.HasIndex(x => x.PlayerId).HasDatabaseName("IX_payment_transactions_player_id");
            e.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("payment_transactions_player_id_fkey");
        });

        m.Entity<PlatformPaymentEventEntity>(e =>
        {
            e.ToTable("platform_payment_events");
            e.HasKey(x => x.EventId).HasName("platform_payment_events_pkey");
            e.Property(x => x.EventId).HasColumnName("event_id").ValueGeneratedOnAdd();
            e.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(32).IsRequired();
            e.Property(x => x.ProviderEventId).HasColumnName("provider_event_id").HasMaxLength(128).IsRequired();
            e.Property(x => x.PaymentId).HasColumnName("payment_id");
            e.Property(x => x.PayloadHash).HasColumnName("payload_hash").IsRequired();
            e.Property(x => x.ReceivedAtUtc).HasColumnName("received_at_utc");
            e.HasIndex(x => new { x.Provider, x.ProviderEventId }).IsUnique().HasDatabaseName("ix_platform_payment_events_provider_event");
            e.HasIndex(x => x.PaymentId).HasDatabaseName("IX_platform_payment_events_payment_id");
            e.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("platform_payment_events_payment_id_fkey");
        });
    }
}

public sealed class PlayerEntity
{
    public string PlayerId { get; set; } = "";
    public string DisplayName { get; set; } = "Player";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public ICollection<ExternalIdentityEntity> Identities { get; set; } = new List<ExternalIdentityEntity>();
    public ICollection<PlayerSessionEntity> Sessions { get; set; } = new List<PlayerSessionEntity>();
    public ICollection<PlayerRatingEntity> Ratings { get; set; } = new List<PlayerRatingEntity>();
    public PlayerWalletEntity? Wallet { get; set; }
    public ICollection<PlayerInventoryEntity> Inventory { get; set; } = new List<PlayerInventoryEntity>();
}

public sealed class ExternalIdentityEntity
{
    public long Id { get; set; }
    public string ProviderSubjectHash { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class PlayerSessionEntity
{
    public Guid Id { get; set; }
    public string TokenHash { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class PlayerRatingEntity
{
    public string PlayerId { get; set; } = "";
    public string Language { get; set; } = "";
    public string DisplayName { get; set; } = "Player";
    public int Rating { get; set; } = 1500;
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class CompletedMatchEntity
{
    public string MatchId { get; set; } = "";
    public string Language { get; set; } = "";
    public string FirstPlayerId { get; set; } = "";
    public string SecondPlayerId { get; set; } = "";
    public int WinnerSeat { get; set; }
    public DateTimeOffset CompletedAtUtc { get; set; }
    public PlayerEntity FirstPlayer { get; set; } = null!;
    public PlayerEntity SecondPlayer { get; set; } = null!;
}

public sealed class DailyChallengeScoreEntity
{
    public string ChallengeDate { get; set; } = "";
    public string Language { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public string DisplayName { get; set; } = "Player";
    public int Score { get; set; }
    public DateTimeOffset SubmittedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class GemWalletEntity
{
    public string PlayerId { get; set; } = "";
    public long PurchasedBalance { get; set; }
    public long FreeBalance { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class GemLedgerEntity
{
    public long Id { get; set; }
    public string PlayerId { get; set; } = "";
    public string Bucket { get; set; } = "";
    public long Delta { get; set; }
    public string Reason { get; set; } = "";
    public string Source { get; set; } = "";
    public string? ExternalReference { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class PlayerWalletEntity
{
    public string PlayerId { get; set; } = "";
    public string CurrencyCode { get; set; } = "COIN";
    public long Balance { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class PlayerInventoryEntity
{
    public string PlayerId { get; set; } = "";
    public string ItemKey { get; set; } = "";
    public long Quantity { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class RewardCatalogEntity
{
    public string RewardKey { get; set; } = "";
    public string ItemKey { get; set; } = "";
    public int Quantity { get; set; }
    public string Source { get; set; } = "";
    public bool Enabled { get; set; }
    public int? DailyLimit { get; set; }
}

public sealed class AdRewardEventEntity
{
    public long EventId { get; set; }
    public string Provider { get; set; } = "";
    public string ProviderEventId { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public string RewardKey { get; set; } = "";
    public string ItemKey { get; set; } = "";
    public int Quantity { get; set; }
    public DateTimeOffset VerifiedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
    public RewardCatalogEntity Reward { get; set; } = null!;
}

public sealed class InventoryTransactionEntity
{
    public long TransactionId { get; set; }
    public string PlayerId { get; set; } = "";
    public string ItemKey { get; set; } = "";
    public long QuantityDelta { get; set; }
    public string Reason { get; set; } = "";
    public string IdempotencyKey { get; set; } = "";
    public string Metadata { get; set; } = "{}";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class PaymentTransactionEntity
{
    public long PaymentId { get; set; }
    public string PlayerId { get; set; } = "";
    public string Provider { get; set; } = "";
    public string ProviderPaymentId { get; set; } = "";
    public string ProductKey { get; set; } = "";
    public string Status { get; set; } = "pending";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class PlatformPaymentEventEntity
{
    public long EventId { get; set; }
    public string Provider { get; set; } = "";
    public string ProviderEventId { get; set; } = "";
    public long PaymentId { get; set; }
    public byte[] PayloadHash { get; set; } = [];
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public PaymentTransactionEntity Payment { get; set; } = null!;
}
