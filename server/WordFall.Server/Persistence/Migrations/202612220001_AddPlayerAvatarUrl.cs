using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace WordFall.Server.Persistence;

[DbContext(typeof(ProviderDbContext))]
[Migration("202612220001_AddPlayerAvatarUrl")]
public sealed class AddPlayerAvatarUrl : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE players ADD COLUMN avatar_url varchar(2048) NULL;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE players DROP COLUMN IF EXISTS avatar_url;
        """);
}
