using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace WordFall.Server.Persistence;
[DbContext(typeof(AccountDbContext))]
[Migration("202612130001_InitialAccountRegistry")]
public sealed class InitialAccountRegistry : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE accounts (
            account_id uuid PRIMARY KEY,
            status varchar(16) NOT NULL DEFAULT 'active',
            created_at_utc timestamptz NOT NULL,
            CONSTRAINT ck_accounts_status CHECK (status IN ('active', 'disabled'))
        );
        CREATE TABLE account_player_links (
            provider varchar(16) NOT NULL,
            player_id varchar(32) NOT NULL,
            account_id uuid NOT NULL REFERENCES accounts(account_id) ON DELETE CASCADE,
            linked_at_utc timestamptz NOT NULL,
            PRIMARY KEY (provider, player_id)
        );
        CREATE INDEX ix_account_player_links_account_id ON account_player_links(account_id);
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DROP TABLE IF EXISTS account_player_links;
        DROP TABLE IF EXISTS accounts;
        """);
}