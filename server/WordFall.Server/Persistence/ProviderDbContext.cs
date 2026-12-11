using Microsoft.EntityFrameworkCore;

namespace WordFall.Server.Persistence;

/// <summary>One schema deployed independently to the VK, Yandex and Guest databases.</summary>
public sealed class ProviderDbContext(DbContextOptions<ProviderDbContext> options) : DbContext(options)
{
    public DbSet<PlayerEntity> Players => Set<PlayerEntity>();
    public DbSet<ExternalIdentityEntity> ExternalIdentities => Set<ExternalIdentityEntity>();
    public DbSet<PlayerSessionEntity> PlayerSessions => Set<PlayerSessionEntity>();
    public DbSet<PlayerRatingEntity> PlayerRatings => Set<PlayerRatingEntity>();
    public DbSet<CompletedMatchEntity> CompletedMatches => Set<CompletedMatchEntity>();
    public DbSet<DailyChallengeScoreEntity> DailyChallengeScores => Set<DailyChallengeScoreEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => ConfigureModel(modelBuilder);

    internal static void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlayerEntity>(entity =>
        {
            entity.ToTable("players");
            entity.HasKey(x => x.PlayerId);
            entity.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32);
            entity.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
        });

        modelBuilder.Entity<ExternalIdentityEntity>(entity =>
        {
            entity.ToTable("player_identities");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.ProviderSubjectHash).HasColumnName("provider_subject_hash").HasMaxLength(64).IsRequired();
            entity.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32);
            entity.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.HasIndex(x => x.ProviderSubjectHash).IsUnique();
            entity.HasOne(x => x.Player).WithMany(x => x.Identities)
                .HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlayerSessionEntity>(entity =>
        {
            entity.ToTable("player_sessions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
            entity.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32);
            entity.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc").IsRequired();
            entity.Property(x => x.RevokedAtUtc).HasColumnName("revoked_at_utc");
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.PlayerId, x.ExpiresAtUtc });
            entity.HasOne(x => x.Player).WithMany(x => x.Sessions)
                .HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlayerRatingEntity>(entity =>
        {
            entity.ToTable("player_ratings");
            entity.HasKey(x => new { x.PlayerId, x.Language });
            entity.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32);
            entity.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
            entity.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(64).IsRequired();
            entity.Property(x => x.Rating).HasColumnName("rating").HasDefaultValue(1500);
            entity.Property(x => x.Wins).HasColumnName("wins").HasDefaultValue(0);
            entity.Property(x => x.Losses).HasColumnName("losses").HasDefaultValue(0);
            entity.Property(x => x.Draws).HasColumnName("draws").HasDefaultValue(0);
            entity.HasIndex(x => new { x.Language, x.Rating });
            entity.HasOne(x => x.Player).WithMany(x => x.Ratings)
                .HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CompletedMatchEntity>(entity =>
        {
            entity.ToTable("completed_matches");
            entity.HasKey(x => x.MatchId);
            entity.Property(x => x.MatchId).HasColumnName("match_id").HasMaxLength(64);
            entity.Property(x => x.Language).HasColumnName("language").HasMaxLength(2).IsRequired();
            entity.Property(x => x.FirstPlayerId).HasColumnName("first_player_id").HasMaxLength(32);
            entity.Property(x => x.SecondPlayerId).HasColumnName("second_player_id").HasMaxLength(32);
            entity.Property(x => x.WinnerSeat).HasColumnName("winner_seat");
            entity.Property(x => x.CompletedAtUtc).HasColumnName("completed_at_utc");
            entity.HasOne(x => x.FirstPlayer).WithMany()
                .HasForeignKey(x => x.FirstPlayerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.SecondPlayer).WithMany()
                .HasForeignKey(x => x.SecondPlayerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DailyChallengeScoreEntity>(entity =>
        {
            entity.ToTable("daily_challenge_scores");
            entity.HasKey(x => new { x.ChallengeDate, x.Language, x.PlayerId });
            entity.Property(x => x.ChallengeDate).HasColumnName("challenge_date").HasMaxLength(10);
            entity.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
            entity.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32);
            entity.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(64).IsRequired();
            entity.Property(x => x.Score).HasColumnName("score");
            entity.Property(x => x.SubmittedAtUtc).HasColumnName("submitted_at_utc");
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
