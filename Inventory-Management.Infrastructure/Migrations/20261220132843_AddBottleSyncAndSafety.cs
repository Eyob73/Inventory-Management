using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory_Management.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBottleSyncAndSafety : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "CustomerBottleBalances",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "BottleTransactions",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NewEmptyBottles",
                table: "BottleTransactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NewFullBottles",
                table: "BottleTransactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PreviousEmptyBottles",
                table: "BottleTransactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PreviousFullBottles",
                table: "BottleTransactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "BottleInventories",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerBottleBalances_TenantId",
                table: "CustomerBottleBalances",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerBottleBalances_TenantId_BottleTypeId",
                table: "CustomerBottleBalances",
                columns: new[] { "TenantId", "BottleTypeId" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"CustomerId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerBottleBalances_TenantId_CustomerId_BottleTypeId",
                table: "CustomerBottleBalances",
                columns: new[] { "TenantId", "CustomerId", "BottleTypeId" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"CustomerId\" IS NOT NULL");

            // Safely reconcile BottleInventories before adding non-negative CHECK constraints.
            // - For bottle types linked to active non-deleted returnable products, align FullBottles
            //   with SUM(Products.QuantityInStock) (matching what the UI previously displayed).
            // - Preserve orphan bottle types (no linked products) untouched except clamping negatives to 0.
            // - Clamp any remaining negative balances to 0 without deleting any historical rows.
            migrationBuilder.Sql(@"
                UPDATE ""BottleInventories"" bi
                SET ""FullBottles"" = sub.stock_sum,
                    ""LastUpdatedAt"" = NOW()
                FROM (
                    SELECT p.""BottleTypeId"",
                           p.""TenantId"",
                           GREATEST(0, COALESCE(SUM(p.""QuantityInStock""), 0))::integer AS stock_sum
                    FROM ""Products"" p
                    WHERE p.""IsReturnable"" = true
                      AND p.""IsDeleted"" = false
                      AND p.""BottleTypeId"" IS NOT NULL
                    GROUP BY p.""BottleTypeId"", p.""TenantId""
                ) sub
                WHERE bi.""BottleTypeId"" = sub.""BottleTypeId""
                  AND (bi.""TenantId"" IS NOT DISTINCT FROM sub.""TenantId"");

                UPDATE ""BottleInventories""
                SET ""FullBottles"" = GREATEST(0, ""FullBottles""),
                    ""EmptyBottles"" = GREATEST(0, ""EmptyBottles""),
                    ""DamagedBottles"" = GREATEST(0, ""DamagedBottles""),
                    ""LostBottles"" = GREATEST(0, ""LostBottles""),
                    ""WithCustomers"" = GREATEST(0, ""WithCustomers"")
                WHERE ""FullBottles"" < 0
                   OR ""EmptyBottles"" < 0
                   OR ""DamagedBottles"" < 0
                   OR ""LostBottles"" < 0
                   OR ""WithCustomers"" < 0;

                UPDATE ""CustomerBottleBalances""
                SET ""Balance"" = GREATEST(0, ""Balance""),
                    ""TotalDeposit"" = GREATEST(0, ""TotalDeposit"")
                WHERE ""Balance"" < 0
                   OR ""TotalDeposit"" < 0;
            ");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerBottleBalances_Balance_NonNegative",
                table: "CustomerBottleBalances",
                sql: "\"Balance\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerBottleBalances_TotalDeposit_NonNegative",
                table: "CustomerBottleBalances",
                sql: "\"TotalDeposit\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_BottleTransactions_CreatedAt",
                table: "BottleTransactions",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_BottleTransactions_ReferenceId",
                table: "BottleTransactions",
                column: "ReferenceId");

            migrationBuilder.CreateIndex(
                name: "IX_BottleTransactions_TenantId",
                table: "BottleTransactions",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_BottleTransactions_TenantId_IdempotencyKey",
                table: "BottleTransactions",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BottleInventories_TenantId",
                table: "BottleInventories",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_BottleInventories_TenantId_BottleTypeId",
                table: "BottleInventories",
                columns: new[] { "TenantId", "BottleTypeId" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BottleInventories_DamagedBottles_NonNegative",
                table: "BottleInventories",
                sql: "\"DamagedBottles\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BottleInventories_EmptyBottles_NonNegative",
                table: "BottleInventories",
                sql: "\"EmptyBottles\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BottleInventories_FullBottles_NonNegative",
                table: "BottleInventories",
                sql: "\"FullBottles\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BottleInventories_LostBottles_NonNegative",
                table: "BottleInventories",
                sql: "\"LostBottles\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BottleInventories_WithCustomers_NonNegative",
                table: "BottleInventories",
                sql: "\"WithCustomers\" >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CustomerBottleBalances_TenantId",
                table: "CustomerBottleBalances");

            migrationBuilder.DropIndex(
                name: "IX_CustomerBottleBalances_TenantId_BottleTypeId",
                table: "CustomerBottleBalances");

            migrationBuilder.DropIndex(
                name: "IX_CustomerBottleBalances_TenantId_CustomerId_BottleTypeId",
                table: "CustomerBottleBalances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerBottleBalances_Balance_NonNegative",
                table: "CustomerBottleBalances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerBottleBalances_TotalDeposit_NonNegative",
                table: "CustomerBottleBalances");

            migrationBuilder.DropIndex(
                name: "IX_BottleTransactions_CreatedAt",
                table: "BottleTransactions");

            migrationBuilder.DropIndex(
                name: "IX_BottleTransactions_ReferenceId",
                table: "BottleTransactions");

            migrationBuilder.DropIndex(
                name: "IX_BottleTransactions_TenantId",
                table: "BottleTransactions");

            migrationBuilder.DropIndex(
                name: "IX_BottleTransactions_TenantId_IdempotencyKey",
                table: "BottleTransactions");

            migrationBuilder.DropIndex(
                name: "IX_BottleInventories_TenantId",
                table: "BottleInventories");

            migrationBuilder.DropIndex(
                name: "IX_BottleInventories_TenantId_BottleTypeId",
                table: "BottleInventories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BottleInventories_DamagedBottles_NonNegative",
                table: "BottleInventories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BottleInventories_EmptyBottles_NonNegative",
                table: "BottleInventories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BottleInventories_FullBottles_NonNegative",
                table: "BottleInventories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BottleInventories_LostBottles_NonNegative",
                table: "BottleInventories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BottleInventories_WithCustomers_NonNegative",
                table: "BottleInventories");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "CustomerBottleBalances");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "BottleTransactions");

            migrationBuilder.DropColumn(
                name: "NewEmptyBottles",
                table: "BottleTransactions");

            migrationBuilder.DropColumn(
                name: "NewFullBottles",
                table: "BottleTransactions");

            migrationBuilder.DropColumn(
                name: "PreviousEmptyBottles",
                table: "BottleTransactions");

            migrationBuilder.DropColumn(
                name: "PreviousFullBottles",
                table: "BottleTransactions");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "BottleInventories");
        }
    }
}
