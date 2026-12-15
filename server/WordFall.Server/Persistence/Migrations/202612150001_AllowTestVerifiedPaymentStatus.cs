using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace WordFall.Server.Persistence;

[DbContext(typeof(ProviderDbContext))]
[Migration("202612150001_AllowTestVerifiedPaymentStatus")]
public sealed class AllowTestVerifiedPaymentStatus : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE payment_transactions
        DROP CONSTRAINT ck_payment_transactions_status;

        ALTER TABLE payment_transactions
        ADD CONSTRAINT ck_payment_transactions_status
        CHECK (status IN ('pending', 'verified', 'test_verified', 'rejected', 'refunded'));
     """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
        ALTER TABLE payment_transactions
        DROP CONSTRAINT ck_payment_transactions_status;

        ALTER TABLE payment_transactions
        ADD CONSTRAINT ck_payment_transactions_status
        CHECK (status IN ('pending', 'verified', 'rejected', 'refunded'));
        """);
    }
}
