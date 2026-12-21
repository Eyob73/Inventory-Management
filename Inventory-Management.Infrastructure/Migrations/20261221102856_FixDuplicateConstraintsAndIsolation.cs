using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory_Management.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FixDuplicateConstraintsAndIsolation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Suppliers_Email",
                table: "Suppliers");

            migrationBuilder.DropIndex(
                name: "IX_Suppliers_PhoneNumber",
                table: "Suppliers");

            migrationBuilder.DropIndex(
                name: "IX_ProductVariants_TenantId_Barcode",
                table: "ProductVariants");

            migrationBuilder.DropIndex(
                name: "IX_ProductVariants_TenantId_SKU",
                table: "ProductVariants");

            migrationBuilder.DropIndex(
                name: "IX_Products_TenantId_Barcode",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Email",
                table: "Customers");

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_TenantId",
                table: "Suppliers",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_TenantId",
                table: "Customers",
                column: "TenantId");

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Categories_TenantId_Name_CI"
                ON "Categories" ("TenantId", LOWER(BTRIM("Name")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false;

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_BottleTypes_TenantId_Name_CI"
                ON "BottleTypes" ("TenantId", LOWER(BTRIM("Name")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false;

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Customers_TenantId_Email_CI"
                ON "Customers" ("TenantId", LOWER(BTRIM("Email")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false
                  AND "Email" IS NOT NULL AND BTRIM("Email") <> '';

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Customers_TenantId_PhoneNumber_CI"
                ON "Customers" ("TenantId", LOWER(BTRIM("PhoneNumber")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false
                  AND "PhoneNumber" IS NOT NULL AND BTRIM("PhoneNumber") <> '';

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Suppliers_TenantId_Email_CI"
                ON "Suppliers" ("TenantId", LOWER(BTRIM("Email")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false
                  AND "Email" IS NOT NULL AND BTRIM("Email") <> '';

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Suppliers_TenantId_PhoneNumber_CI"
                ON "Suppliers" ("TenantId", LOWER(BTRIM("PhoneNumber")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false
                  AND "PhoneNumber" IS NOT NULL AND BTRIM("PhoneNumber") <> '';

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Products_TenantId_Barcode_CI"
                ON "Products" ("TenantId", LOWER(BTRIM("Barcode")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false
                  AND "Barcode" IS NOT NULL AND BTRIM("Barcode") <> '';

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_ProductVariants_TenantId_SKU_CI"
                ON "ProductVariants" ("TenantId", LOWER(BTRIM("SKU")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false;

                CREATE UNIQUE INDEX IF NOT EXISTS "IX_ProductVariants_TenantId_Barcode_CI"
                ON "ProductVariants" ("TenantId", LOWER(BTRIM("Barcode")))
                WHERE "TenantId" IS NOT NULL AND "IsDeleted" = false
                  AND "Barcode" IS NOT NULL AND BTRIM("Barcode") <> '';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS "IX_Categories_TenantId_Name_CI";
                DROP INDEX IF EXISTS "IX_BottleTypes_TenantId_Name_CI";
                DROP INDEX IF EXISTS "IX_Customers_TenantId_Email_CI";
                DROP INDEX IF EXISTS "IX_Customers_TenantId_PhoneNumber_CI";
                DROP INDEX IF EXISTS "IX_Suppliers_TenantId_Email_CI";
                DROP INDEX IF EXISTS "IX_Suppliers_TenantId_PhoneNumber_CI";
                DROP INDEX IF EXISTS "IX_Products_TenantId_Barcode_CI";
                DROP INDEX IF EXISTS "IX_ProductVariants_TenantId_SKU_CI";
                DROP INDEX IF EXISTS "IX_ProductVariants_TenantId_Barcode_CI";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Suppliers_TenantId",
                table: "Suppliers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_TenantId",
                table: "Customers");

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_Email",
                table: "Suppliers",
                column: "Email",
                unique: true,
                filter: "\"Email\" IS NOT NULL AND \"Email\" <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_PhoneNumber",
                table: "Suppliers",
                column: "PhoneNumber",
                unique: true,
                filter: "\"PhoneNumber\" IS NOT NULL AND \"PhoneNumber\" <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_ProductVariants_TenantId_Barcode",
                table: "ProductVariants",
                columns: new[] { "TenantId", "Barcode" },
                unique: true,
                filter: "\"IsDeleted\" = false AND \"Barcode\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProductVariants_TenantId_SKU",
                table: "ProductVariants",
                columns: new[] { "TenantId", "SKU" },
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_Products_TenantId_Barcode",
                table: "Products",
                columns: new[] { "TenantId", "Barcode" },
                unique: true,
                filter: "\"IsDeleted\" = false AND \"Barcode\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Email",
                table: "Customers",
                column: "Email",
                unique: true);
        }
    }
}
