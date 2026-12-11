using Microsoft.EntityFrameworkCore;

namespace WordFall.Server.Persistence;

/// <summary>
/// Schema shared by the three physically separate provider databases.
/// A context instance is always created for exactly one provider database.
/// </summary>
public sealed class ProviderDbContext(DbContextOptions<ProviderDbContext> options) : DbContext(options)
{
    public DbSet<PlayerEntity> Players => Set<PlayerEntity>();
    public DbSet<ExternalIdentityEntity> ExternalIdentities => Set<ExternalIdentityEntity>();
    public DbSet<PlayerSessionEntity> PlayerSessions => Set<PlayerSessionEntity>();
    public DbSet<PlayerRatingEntity> PlayerRatings => Set<PlayerRatingEntity>();
    public DbSet<CompletedMatchEntity> CompletedMatches => Set<CompletedMatchEntity>();
    public DbSet<DailyChallengeScoreEntity> DailyChallengeScores => Set<DailyChallengeScoreEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlayerEntity>(entity =>
        {
            entity.ToTable("players");
            entity.HasKey(x => x.PlayerId);
            entity.Property(x => x.PlayerId).HasMaxLength(32);
            entity.Property(x => x.DisplayName).HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreatedAtUtc).IsRequired();
            entity.Property(x => x.UpdatedAtUtc).IsRequired();
        });

        modelBuilder.Entity<ExternalIdentityEntity>(entity =>
        {
            entity.ToTable("player_identities");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ProviderSubjectHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreatedAtUtc).IsRequired();
            entity.HasIndex(x => x.ProviderSubjectHash).IsUnique();
            entity.HasOne(x => x.Player).WithMany(x => x.Identities)
                .HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlayerSessionEntity>(entity =>
        {
            entity.ToTable("player_sessions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreatedAtUtc).IsRequired();
            entity.Property(x => x.ExpiresAtUtc).IsRequired();
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.PlayerId, x.ExpiresAtUtc });
            entity.HasOne(x => x.Player).WithMany(x => x.Sessions)
                .HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlayerRatingEntity>(entity =>
        {
            entity.ToTable("player_ratings");
            entity.HasKey(x => new { x.PlayerId, x.Language });
            entity.Property(x => x.Language).HasMaxLength(2);
            entity.Property(x => x.DisplayName).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.Language, x.Rating });
            entity.HasOne(x => x.Player).WithMany(x => x.Ratings)
                .HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CompletedMatchEntity>(entity =>
        {
            entity.ToTable("completed_matches");
            entity.HasKey(x => x.MatchId);
            entity.Property(x => x.MatchId).HasMaxLength(64);
            entity.Property(x => x.Language).HasMaxLength(2).IsRequired();
            entity.HasOne(x => x.FirstPlayer).WithMany()
                .HasForeignKey(x => x.FirstPlayerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.SecondPlayer).WithMany()
                .HasForeignKey(x => x.SecondPlayerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DailyChallengeScoreEntity>(entity =>
        {
            entity.ToTable("daily_challenge_scores");
            entity.HasKey(x => new { x.ChallengeDate, x.Language, x.PlayerId });
            entity.Property(x => x.ChallengeDate).HasMaxLength(10);
            entity.Property(x => x.Language).HasMaxLength(2);
            entity.Property(x => x.DisplayName).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.ChallengeDate, x.Language, x.Score });
            entity.HasOne(x => x.Player).WithMany()
                .HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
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
}

public sealed class ExternalIdentityEntity
{
    public long Id { get; set; }
    /// <summary>SHA-256 of the provider subject; raw external IDs are not persisted.</summary>
    public string ProviderSubjectHash { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public PlayerEntity Player { get; set; } = null!;
}

public sealed class PlayerSessionEntity
{
    public Guid Id { get; set; }
    /// <summary>SHA-256 of a refresh/session secret; never store bearer secrets.</summary>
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
