using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory_Management.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SyncProductBottleDepositAmounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Non-destructive, idempotent data reconciliation:
            // Synchronize any active returnable products whose cached BottleDepositAmount
            // drifted from their associated BottleType.DepositAmount.
            // Historical Sales, SaleItems, Purchases, PurchaseItems, BottleTransactions,
            // and CustomerBottleBalances are intentionally left untouched.
            migrationBuilder.Sql(
                """
                UPDATE "Products" AS p
                SET "BottleDepositAmount" = ROUND(bt."DepositAmount", 2),
                    "UpdatedAt" = NOW()
                FROM "BottleTypes" AS bt
                WHERE p."BottleTypeId" = bt."Id"
                  AND p."IsDeleted" = false
                  AND bt."IsDeleted" = false
                  AND p."IsReturnable" = true
                  AND (p."TenantId" IS NOT DISTINCT FROM bt."TenantId")
                  AND p."BottleDepositAmount" IS DISTINCT FROM ROUND(bt."DepositAmount", 2);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data reconciliation migration only; prior drifted product deposit snapshots are not restored.
        }
    }
}

