using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory_Management.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStockBatchesAndCostTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "Sales",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedAmount",
                table: "Sales",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "ReturnedQuantity",
                table: "SaleItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedTotalCost",
                table: "SaleItems",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalCost",
                table: "SaleItems",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "SaleItems",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "Purchases",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReturnedQuantity",
                table: "PurchaseItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "InventoryTransactions",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StockBatchId",
                table: "InventoryTransactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalCost",
                table: "InventoryTransactions",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "InventoryTransactions",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StockBatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: true),
                    PurchaseItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SourceReferenceId = table.Column<Guid>(type: "uuid", nullable: true),
                    BatchNumber = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    InitialQuantity = table.Column<int>(type: "integer", nullable: false),
                    RemainingQuantity = table.Column<int>(type: "integer", nullable: false),
                    UnitCost = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    TotalCost = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockBatches", x => x.Id);
                    table.CheckConstraint("CK_StockBatches_InitialQuantity_Positive", "\"InitialQuantity\" > 0");
                    table.CheckConstraint("CK_StockBatches_RemainingQuantity_Range", "\"RemainingQuantity\" >= 0 AND \"RemainingQuantity\" <= \"InitialQuantity\"");
                    table.CheckConstraint("CK_StockBatches_TotalCost_NonNegative", "\"TotalCost\" >= 0");
                    table.CheckConstraint("CK_StockBatches_UnitCost_NonNegative", "\"UnitCost\" >= 0");
                    table.ForeignKey(
                        name: "FK_StockBatches_ProductVariants_ProductVariantId",
                        column: x => x.ProductVariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockBatches_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockBatches_PurchaseItems_PurchaseItemId",
                        column: x => x.PurchaseItemId,
                        principalTable: "PurchaseItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockBatchAllocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    StockBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    InventoryTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                    SaleItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    AllocationType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    UnitCost = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    TotalCost = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ReversedQuantity = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockBatchAllocations", x => x.Id);
                    table.CheckConstraint("CK_StockBatchAllocations_Quantity_Positive", "\"Quantity\" > 0");
                    table.CheckConstraint("CK_StockBatchAllocations_ReversedQuantity_Range", "\"ReversedQuantity\" >= 0 AND \"ReversedQuantity\" <= \"Quantity\"");
                    table.CheckConstraint("CK_StockBatchAllocations_TotalCost_NonNegative", "\"TotalCost\" >= 0");
                    table.CheckConstraint("CK_StockBatchAllocations_UnitCost_NonNegative", "\"UnitCost\" >= 0");
                    table.ForeignKey(
                        name: "FK_StockBatchAllocations_InventoryTransactions_InventoryTransa~",
                        column: x => x.InventoryTransactionId,
                        principalTable: "InventoryTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_StockBatchAllocations_SaleItems_SaleItemId",
                        column: x => x.SaleItemId,
                        principalTable: "SaleItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_StockBatchAllocations_StockBatches_StockBatchId",
                        column: x => x.StockBatchId,
                        principalTable: "StockBatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_TenantId",
                table: "Sales",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Sales_TenantId_IdempotencyKey",
                table: "Sales",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_ReturnedAmount_NonNegative",
                table: "Sales",
                sql: "\"ReturnedAmount\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleItems_ReturnedQuantity_Range",
                table: "SaleItems",
                sql: "\"ReturnedQuantity\" >= 0 AND \"ReturnedQuantity\" <= \"Quantity\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleItems_UnitCost_NonNegative",
                table: "SaleItems",
                sql: "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_Purchases_TenantId",
                table: "Purchases",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Purchases_TenantId_IdempotencyKey",
                table: "Purchases",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseItems_ReturnedQuantity_Range",
                table: "PurchaseItems",
                sql: "\"ReturnedQuantity\" >= 0 AND \"ReturnedQuantity\" <= \"Quantity\"");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryTransactions_StockBatchId",
                table: "InventoryTransactions",
                column: "StockBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryTransactions_TenantId",
                table: "InventoryTransactions",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryTransactions_TenantId_IdempotencyKey",
                table: "InventoryTransactions",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockBatchAllocations_InventoryTransactionId",
                table: "StockBatchAllocations",
                column: "InventoryTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_StockBatchAllocations_SaleItemId",
                table: "StockBatchAllocations",
                column: "SaleItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockBatchAllocations_StockBatchId",
                table: "StockBatchAllocations",
                column: "StockBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockBatchAllocations_TenantId_AllocationType",
                table: "StockBatchAllocations",
                columns: new[] { "TenantId", "AllocationType" });

            migrationBuilder.CreateIndex(
                name: "IX_StockBatches_FIFO_Lookup",
                table: "StockBatches",
                columns: new[] { "TenantId", "ProductId", "ProductVariantId", "RemainingQuantity", "ReceivedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_StockBatches_ProductId",
                table: "StockBatches",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_StockBatches_ProductVariantId",
                table: "StockBatches",
                column: "ProductVariantId");

            migrationBuilder.CreateIndex(
                name: "IX_StockBatches_PurchaseItemId",
                table: "StockBatches",
                column: "PurchaseItemId",
                unique: true,
                filter: "\"PurchaseItemId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockBatches_TenantId_SourceType_SourceReferenceId",
                table: "StockBatches",
                columns: new[] { "TenantId", "SourceType", "SourceReferenceId" });

            migrationBuilder.AddForeignKey(
                name: "FK_InventoryTransactions_StockBatches_StockBatchId",
                table: "InventoryTransactions",
                column: "StockBatchId",
                principalTable: "StockBatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Safe, idempotent backfill: create LegacyBackfill stock batches for existing on-hand simple products
            migrationBuilder.Sql(@"
                WITH simple_purchase_avg AS (
                    SELECT
                        pi.""ProductId"",
                        SUM(pi.""TotalCost"") / NULLIF(SUM(pi.""Quantity""), 0) AS avg_cost
                    FROM ""PurchaseItems"" pi
                    INNER JOIN ""Purchases"" pu ON pu.""Id"" = pi.""PurchaseId""
                    WHERE pu.""Status"" = 'Completed'
                      AND pi.""ProductVariantId"" IS NULL
                      AND pi.""Quantity"" > 0
                    GROUP BY pi.""ProductId""
                )
                INSERT INTO ""StockBatches"" (
                    ""Id"",
                    ""TenantId"",
                    ""ProductId"",
                    ""ProductVariantId"",
                    ""PurchaseItemId"",
                    ""SourceType"",
                    ""SourceReferenceId"",
                    ""BatchNumber"",
                    ""InitialQuantity"",
                    ""RemainingQuantity"",
                    ""UnitCost"",
                    ""TotalCost"",
                    ""ReceivedAt"",
                    ""Notes"",
                    ""CreatedBy"",
                    ""CreatedAt""
                )
                SELECT
                    gen_random_uuid(),
                    p.""TenantId"",
                    p.""Id"",
                    NULL,
                    NULL,
                    'LegacyBackfill',
                    NULL,
                    LEFT('LEGACY-' || COALESCE(NULLIF(p.""SKU"", ''), p.""Id""::text), 80),
                    p.""QuantityInStock"",
                    p.""QuantityInStock"",
                    GREATEST(0, ROUND(COALESCE(spa.avg_cost, p.""Cost"", 0)::numeric, 2)),
                    GREATEST(0, ROUND((p.""QuantityInStock"" * GREATEST(0, ROUND(COALESCE(spa.avg_cost, p.""Cost"", 0)::numeric, 2)))::numeric, 2)),
                    COALESCE(p.""CreatedAt"", NOW() AT TIME ZONE 'UTC'),
                    'Initial cost layer backfilled from pre-migration stock balance.',
                    'Migration',
                    NOW() AT TIME ZONE 'UTC'
                FROM ""Products"" p
                LEFT JOIN simple_purchase_avg spa ON spa.""ProductId"" = p.""Id""
                WHERE p.""IsDeleted"" = false
                  AND p.""HasVariants"" = false
                  AND p.""QuantityInStock"" > 0
                  AND NOT EXISTS (
                      SELECT 1
                      FROM ""StockBatches"" sb
                      WHERE sb.""ProductId"" = p.""Id""
                        AND sb.""ProductVariantId"" IS NULL
                  );
            ");

            // Safe, idempotent backfill: create LegacyBackfill stock batches for existing on-hand product variants
            migrationBuilder.Sql(@"
                WITH variant_purchase_avg AS (
                    SELECT
                        pi.""ProductVariantId"",
                        SUM(pi.""TotalCost"") / NULLIF(SUM(pi.""Quantity""), 0) AS avg_cost
                    FROM ""PurchaseItems"" pi
                    INNER JOIN ""Purchases"" pu ON pu.""Id"" = pi.""PurchaseId""
                    WHERE pu.""Status"" = 'Completed'
                      AND pi.""ProductVariantId"" IS NOT NULL
                      AND pi.""Quantity"" > 0
                    GROUP BY pi.""ProductVariantId""
                )
                INSERT INTO ""StockBatches"" (
                    ""Id"",
                    ""TenantId"",
                    ""ProductId"",
                    ""ProductVariantId"",
                    ""PurchaseItemId"",
                    ""SourceType"",
                    ""SourceReferenceId"",
                    ""BatchNumber"",
                    ""InitialQuantity"",
                    ""RemainingQuantity"",
                    ""UnitCost"",
                    ""TotalCost"",
                    ""ReceivedAt"",
                    ""Notes"",
                    ""CreatedBy"",
                    ""CreatedAt""
                )
                SELECT
                    gen_random_uuid(),
                    pv.""TenantId"",
                    pv.""ProductId"",
                    pv.""Id"",
                    NULL,
                    'LegacyBackfill',
                    NULL,
                    LEFT('LEGACY-' || COALESCE(NULLIF(pv.""SKU"", ''), pv.""Id""::text), 80),
                    pv.""StockQuantity"",
                    pv.""StockQuantity"",
                    GREATEST(0, ROUND(COALESCE(
                        vpa.avg_cost,
                        CASE WHEN pv.""Cost"" > 0 THEN pv.""Cost"" ELSE NULLIF(pv.""PurchasePrice"", 0) END,
                        p.""Cost"",
                        0)::numeric, 2)),
                    GREATEST(0, ROUND((pv.""StockQuantity"" * GREATEST(0, ROUND(COALESCE(
                        vpa.avg_cost,
                        CASE WHEN pv.""Cost"" > 0 THEN pv.""Cost"" ELSE NULLIF(pv.""PurchasePrice"", 0) END,
                        p.""Cost"",
                        0)::numeric, 2)))::numeric, 2)),
                    COALESCE(pv.""CreatedAt"", NOW() AT TIME ZONE 'UTC'),
                    'Initial variant cost layer backfilled from pre-migration stock balance.',
                    'Migration',
                    NOW() AT TIME ZONE 'UTC'
                FROM ""ProductVariants"" pv
                INNER JOIN ""Products"" p ON p.""Id"" = pv.""ProductId""
                LEFT JOIN variant_purchase_avg vpa ON vpa.""ProductVariantId"" = pv.""Id""
                WHERE pv.""IsDeleted"" = false
                  AND p.""IsDeleted"" = false
                  AND p.""HasVariants"" = true
                  AND pv.""StockQuantity"" > 0
                  AND NOT EXISTS (
                      SELECT 1
                      FROM ""StockBatches"" sb
                      WHERE sb.""ProductVariantId"" = pv.""Id""
                  );
            ");

            // Safe, idempotent backfill: snapshot historical SaleItems.UnitCost / TotalCost where null
            migrationBuilder.Sql(@"
                WITH simple_purchase_avg AS (
                    SELECT
                        pi.""ProductId"",
                        SUM(pi.""TotalCost"") / NULLIF(SUM(pi.""Quantity""), 0) AS avg_cost
                    FROM ""PurchaseItems"" pi
                    INNER JOIN ""Purchases"" pu ON pu.""Id"" = pi.""PurchaseId""
                    WHERE pu.""Status"" = 'Completed'
                      AND pi.""ProductVariantId"" IS NULL
                      AND pi.""Quantity"" > 0
                    GROUP BY pi.""ProductId""
                ),
                variant_purchase_avg AS (
                    SELECT
                        pi.""ProductVariantId"",
                        SUM(pi.""TotalCost"") / NULLIF(SUM(pi.""Quantity""), 0) AS avg_cost
                    FROM ""PurchaseItems"" pi
                    INNER JOIN ""Purchases"" pu ON pu.""Id"" = pi.""PurchaseId""
                    WHERE pu.""Status"" = 'Completed'
                      AND pi.""ProductVariantId"" IS NOT NULL
                      AND pi.""Quantity"" > 0
                    GROUP BY pi.""ProductVariantId""
                ),
                resolved_costs AS (
                    SELECT
                        si.""Id"",
                        GREATEST(0, ROUND(COALESCE(
                            CASE WHEN si.""ProductVariantId"" IS NOT NULL THEN vpa.avg_cost ELSE spa.avg_cost END,
                            CASE WHEN si.""ProductVariantId"" IS NOT NULL THEN
                                CASE WHEN pv.""Cost"" > 0 THEN pv.""Cost"" ELSE NULLIF(pv.""PurchasePrice"", 0) END
                            ELSE NULL END,
                            p.""Cost"",
                            0)::numeric, 2)) AS unit_cost,
                        si.""Quantity""
                    FROM ""SaleItems"" si
                    LEFT JOIN ""Products"" p ON p.""Id"" = si.""ProductId""
                    LEFT JOIN ""ProductVariants"" pv ON pv.""Id"" = si.""ProductVariantId""
                    LEFT JOIN simple_purchase_avg spa ON spa.""ProductId"" = si.""ProductId""
                    LEFT JOIN variant_purchase_avg vpa ON vpa.""ProductVariantId"" = si.""ProductVariantId""
                    WHERE si.""UnitCost"" IS NULL
                )
                UPDATE ""SaleItems"" si
                SET ""UnitCost"" = rc.unit_cost,
                    ""TotalCost"" = GREATEST(0, ROUND((rc.""Quantity"" * rc.unit_cost)::numeric, 2))
                FROM resolved_costs rc
                WHERE si.""Id"" = rc.""Id""
                  AND si.""UnitCost"" IS NULL;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InventoryTransactions_StockBatches_StockBatchId",
                table: "InventoryTransactions");

            migrationBuilder.DropTable(
                name: "StockBatchAllocations");

            migrationBuilder.DropTable(
                name: "StockBatches");

            migrationBuilder.DropIndex(
                name: "IX_Sales_TenantId",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_Sales_TenantId_IdempotencyKey",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_ReturnedAmount_NonNegative",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleItems_ReturnedQuantity_Range",
                table: "SaleItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleItems_UnitCost_NonNegative",
                table: "SaleItems");

            migrationBuilder.DropIndex(
                name: "IX_Purchases_TenantId",
                table: "Purchases");

            migrationBuilder.DropIndex(
                name: "IX_Purchases_TenantId_IdempotencyKey",
                table: "Purchases");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseItems_ReturnedQuantity_Range",
                table: "PurchaseItems");

            migrationBuilder.DropIndex(
                name: "IX_InventoryTransactions_StockBatchId",
                table: "InventoryTransactions");

            migrationBuilder.DropIndex(
                name: "IX_InventoryTransactions_TenantId",
                table: "InventoryTransactions");

            migrationBuilder.DropIndex(
                name: "IX_InventoryTransactions_TenantId_IdempotencyKey",
                table: "InventoryTransactions");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ReturnedAmount",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ReturnedQuantity",
                table: "SaleItems");

            migrationBuilder.DropColumn(
                name: "ReturnedTotalCost",
                table: "SaleItems");

            migrationBuilder.DropColumn(
                name: "TotalCost",
                table: "SaleItems");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "SaleItems");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "Purchases");

            migrationBuilder.DropColumn(
                name: "ReturnedQuantity",
                table: "PurchaseItems");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "InventoryTransactions");

            migrationBuilder.DropColumn(
                name: "StockBatchId",
                table: "InventoryTransactions");

            migrationBuilder.DropColumn(
                name: "TotalCost",
                table: "InventoryTransactions");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "InventoryTransactions");
        }
    }
}
