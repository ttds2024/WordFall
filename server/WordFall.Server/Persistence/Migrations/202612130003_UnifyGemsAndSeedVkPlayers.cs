using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace WordFall.Server.Persistence.Migrations;

[DbContext(typeof(ProviderDbContext))]
[Migration("202612130003_UnifyGemsAndSeedVkPlayers")]
public sealed class UnifyGemsAndSeedVkPlayers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE gem_wallets
            ADD COLUMN balance bigint NOT NULL DEFAULT 0;
        UPDATE gem_wallets SET balance = purchased_balance + free_balance;
        ALTER TABLE gem_wallets
            DROP CONSTRAINT ck_gem_wallets_purchased_balance,
            DROP CONSTRAINT ck_gem_wallets_free_balance,
            DROP COLUMN purchased_balance,
            DROP COLUMN free_balance;
        ALTER TABLE gem_wallets
            ADD CONSTRAINT ck_gem_wallets_balance CHECK (balance >= 0);

        ALTER TABLE gem_ledger DROP CONSTRAINT gem_ledger_bucket_check;
        UPDATE gem_ledger SET bucket = 'unified';
        ALTER TABLE gem_ledger
            ALTER COLUMN bucket SET DEFAULT 'unified',
            ADD CONSTRAINT ck_gem_ledger_bucket CHECK (bucket = 'unified');
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE gem_ledger DROP CONSTRAINT ck_gem_ledger_bucket;
        UPDATE gem_ledger SET bucket = 'purchased';
        ALTER TABLE gem_ledger ALTER COLUMN bucket DROP DEFAULT;
        ALTER TABLE gem_ledger ADD CONSTRAINT gem_ledger_bucket_check
            CHECK (bucket IN ('free', 'purchased'));
        ALTER TABLE gem_wallets DROP CONSTRAINT ck_gem_wallets_balance;
        ALTER TABLE gem_wallets
            ADD COLUMN purchased_balance bigint NOT NULL DEFAULT 0,
            ADD COLUMN free_balance bigint NOT NULL DEFAULT 0;
        UPDATE gem_wallets SET purchased_balance = balance;
        ALTER TABLE gem_wallets DROP COLUMN balance;
        ALTER TABLE gem_wallets
            ADD CONSTRAINT ck_gem_wallets_purchased_balance CHECK (purchased_balance >= 0),
            ADD CONSTRAINT ck_gem_wallets_free_balance CHECK (free_balance >= 0 AND free_balance <= 500);
        """);
}
