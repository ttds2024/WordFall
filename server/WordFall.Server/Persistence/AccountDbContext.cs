using Microsoft.EntityFrameworkCore;
namespace WordFall.Server.Persistence;
/// <summary>Central account registry; gameplay data remains provider-local.</summary>
public sealed class AccountDbContext(DbContextOptions<AccountDbContext> options) : DbContext(options)
{
    public DbSet<WordFallAccountEntity> Accounts => Set<WordFallAccountEntity>();
    public DbSet<AccountPlayerLinkEntity> PlayerLinks => Set<AccountPlayerLinkEntity>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) => ConfigureModel(modelBuilder);
    internal static void ConfigureModel(ModelBuilder m)
    {
        m.Entity<WordFallAccountEntity>(e => {
            e.ToTable("accounts", t => t.HasCheckConstraint("ck_accounts_status", "status IN ('active', 'disabled')"));
            e.HasKey(x => x.AccountId).HasName("accounts_pkey");
            e.Property(x => x.AccountId).HasColumnName("account_id");
            e.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).IsRequired().HasDefaultValue("active");
            e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        });
        m.Entity<AccountPlayerLinkEntity>(e => {
            e.ToTable("account_player_links");
            e.HasKey(x => new { x.Provider, x.PlayerId }).HasName("account_player_links_pkey");
            e.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(16).IsRequired();
            e.Property(x => x.PlayerId).HasColumnName("player_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
            e.Property(x => x.LinkedAtUtc).HasColumnName("linked_at_utc").IsRequired();
            e.HasIndex(x => x.AccountId).HasDatabaseName("ix_account_player_links_account_id");
            e.HasOne(x => x.Account).WithMany(x => x.PlayerLinks).HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("account_player_links_account_id_fkey");
        });
    }
}
public sealed class WordFallAccountEntity
{
    public Guid AccountId { get; set; }
    public string Status { get; set; } = "active";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public ICollection<AccountPlayerLinkEntity> PlayerLinks { get; set; } = new List<AccountPlayerLinkEntity>();
}
public sealed class AccountPlayerLinkEntity
{
    public string Provider { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public Guid AccountId { get; set; }
    public DateTimeOffset LinkedAtUtc { get; set; }
    public WordFallAccountEntity Account { get; set; } = null!;
}