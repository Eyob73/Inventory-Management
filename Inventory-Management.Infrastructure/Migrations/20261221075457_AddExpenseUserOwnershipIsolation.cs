using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory_Management.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExpenseUserOwnershipIsolation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RecurringExpenses_TenantId_IdempotencyKey",
                table: "RecurringExpenses");

            migrationBuilder.DropIndex(
                name: "IX_RecurringExpenses_TenantId_Status_NextDueDate",
                table: "RecurringExpenses");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseSettings_TenantId",
                table: "ExpenseSettings");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_CategoryId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_IdempotencyKey",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_PaymentMethodId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_RecurringExpenseId_RecurringPeriodKey",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_Status",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePaymentMethods_TenantId_IsActive_SortOrder",
                table: "ExpensePaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePaymentMethods_TenantId_NormalizedName",
                table: "ExpensePaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseCategories_TenantId_IsActive_SortOrder",
                table: "ExpenseCategories");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseCategories_TenantId_NormalizedName",
                table: "ExpenseCategories");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseBudgets_TenantId_CategoryId",
                table: "ExpenseBudgets");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseBudgets_TenantId_IdempotencyKey",
                table: "ExpenseBudgets");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseBudgets_TenantId_IsActive_StartDate_EndDate",
                table: "ExpenseBudgets");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseAuditLogs_TenantId_EntityType_EntityId",
                table: "ExpenseAuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseAuditLogs_TenantId_TimestampUtc",
                table: "ExpenseAuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseAttachments_TenantId_ExpenseId",
                table: "ExpenseAttachments");

            migrationBuilder.AddColumn<string>(
                name: "OwnerUserId",
                table: "RecurringExpenses",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnerUserId",
                table: "ExpenseSettings",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnerUserId",
                table: "Expenses",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnerUserId",
                table: "ExpensePaymentMethods",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnerUserId",
                table: "ExpenseCategories",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnerUserId",
                table: "ExpenseBudgets",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnerUserId",
                table: "ExpenseAuditLogs",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnerUserId",
                table: "ExpenseAttachments",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            // Conservative ownership backfill for existing production records.
            // Never arbitrarily assign rows to a current/default user; records whose
            // creator cannot be verified against AspNetUsers remain OwnerUserId = NULL
            // and are quarantined (hidden from all user-scoped queries and background jobs).
            migrationBuilder.Sql("""
                UPDATE "Expenses" e
                SET "OwnerUserId" = NULLIF(TRIM(e."CreatedByUserId"), '')
                WHERE e."OwnerUserId" IS NULL
                  AND NULLIF(TRIM(e."CreatedByUserId"), '') IS NOT NULL
                  AND LOWER(TRIM(e."CreatedByUserId")) <> 'system'
                  AND EXISTS (
                      SELECT 1 FROM "AspNetUsers" u
                      WHERE u."Id" = NULLIF(TRIM(e."CreatedByUserId"), '')
                  );

                UPDATE "RecurringExpenses" r
                SET "OwnerUserId" = NULLIF(TRIM(r."CreatedByUserId"), '')
                WHERE r."OwnerUserId" IS NULL
                  AND NULLIF(TRIM(r."CreatedByUserId"), '') IS NOT NULL
                  AND LOWER(TRIM(r."CreatedByUserId")) <> 'system'
                  AND EXISTS (
                      SELECT 1 FROM "AspNetUsers" u
                      WHERE u."Id" = NULLIF(TRIM(r."CreatedByUserId"), '')
                  );

                UPDATE "ExpenseBudgets" b
                SET "OwnerUserId" = NULLIF(TRIM(b."CreatedByUserId"), '')
                WHERE b."OwnerUserId" IS NULL
                  AND NULLIF(TRIM(b."CreatedByUserId"), '') IS NOT NULL
                  AND LOWER(TRIM(b."CreatedByUserId")) <> 'system'
                  AND EXISTS (
                      SELECT 1 FROM "AspNetUsers" u
                      WHERE u."Id" = NULLIF(TRIM(b."CreatedByUserId"), '')
                  );

                UPDATE "ExpenseCategories" c
                SET "OwnerUserId" = src."PerformedByUserId"
                FROM (
                    SELECT DISTINCT ON (a."TenantId", a."EntityId")
                        a."TenantId",
                        a."EntityId",
                        NULLIF(TRIM(a."PerformedByUserId"), '') AS "PerformedByUserId"
                    FROM "ExpenseAuditLogs" a
                    WHERE a."EntityType" = 'ExpenseCategory'
                      AND a."Action" = 'Created'
                      AND NULLIF(TRIM(a."PerformedByUserId"), '') IS NOT NULL
                      AND LOWER(TRIM(a."PerformedByUserId")) <> 'system'
                      AND EXISTS (
                          SELECT 1 FROM "AspNetUsers" u
                          WHERE u."Id" = NULLIF(TRIM(a."PerformedByUserId"), '')
                      )
                    ORDER BY a."TenantId", a."EntityId", a."TimestampUtc" ASC
                ) src
                WHERE c."Id" = src."EntityId"
                  AND c."TenantId" IS NOT DISTINCT FROM src."TenantId"
                  AND c."IsSystemDefault" = false
                  AND c."OwnerUserId" IS NULL;

                UPDATE "ExpensePaymentMethods" pm
                SET "OwnerUserId" = src."PerformedByUserId"
                FROM (
                    SELECT DISTINCT ON (a."TenantId", a."EntityId")
                        a."TenantId",
                        a."EntityId",
                        NULLIF(TRIM(a."PerformedByUserId"), '') AS "PerformedByUserId"
                    FROM "ExpenseAuditLogs" a
                    WHERE a."EntityType" = 'ExpensePaymentMethod'
                      AND a."Action" = 'Created'
                      AND NULLIF(TRIM(a."PerformedByUserId"), '') IS NOT NULL
                      AND LOWER(TRIM(a."PerformedByUserId")) <> 'system'
                      AND EXISTS (
                          SELECT 1 FROM "AspNetUsers" u
                          WHERE u."Id" = NULLIF(TRIM(a."PerformedByUserId"), '')
                      )
                    ORDER BY a."TenantId", a."EntityId", a."TimestampUtc" ASC
                ) src
                WHERE pm."Id" = src."EntityId"
                  AND pm."TenantId" IS NOT DISTINCT FROM src."TenantId"
                  AND pm."IsSystemDefault" = false
                  AND pm."OwnerUserId" IS NULL;

                UPDATE "ExpenseAttachments" att
                SET "OwnerUserId" = e."OwnerUserId"
                FROM "Expenses" e
                WHERE att."ExpenseId" = e."Id"
                  AND att."TenantId" IS NOT DISTINCT FROM e."TenantId"
                  AND att."OwnerUserId" IS NULL
                  AND e."OwnerUserId" IS NOT NULL;

                UPDATE "ExpenseAuditLogs" a
                SET "OwnerUserId" = e."OwnerUserId"
                FROM "Expenses" e
                WHERE a."EntityType" = 'Expense'
                  AND a."EntityId" = e."Id"
                  AND a."TenantId" IS NOT DISTINCT FROM e."TenantId"
                  AND a."OwnerUserId" IS NULL
                  AND e."OwnerUserId" IS NOT NULL;

                UPDATE "ExpenseAuditLogs" a
                SET "OwnerUserId" = r."OwnerUserId"
                FROM "RecurringExpenses" r
                WHERE a."EntityType" = 'RecurringExpense'
                  AND a."EntityId" = r."Id"
                  AND a."TenantId" IS NOT DISTINCT FROM r."TenantId"
                  AND a."OwnerUserId" IS NULL
                  AND r."OwnerUserId" IS NOT NULL;

                UPDATE "ExpenseAuditLogs" a
                SET "OwnerUserId" = b."OwnerUserId"
                FROM "ExpenseBudgets" b
                WHERE a."EntityType" = 'ExpenseBudget'
                  AND a."EntityId" = b."Id"
                  AND a."TenantId" IS NOT DISTINCT FROM b."TenantId"
                  AND a."OwnerUserId" IS NULL
                  AND b."OwnerUserId" IS NOT NULL;

                UPDATE "ExpenseAuditLogs" a
                SET "OwnerUserId" = c."OwnerUserId"
                FROM "ExpenseCategories" c
                WHERE a."EntityType" = 'ExpenseCategory'
                  AND a."EntityId" = c."Id"
                  AND a."TenantId" IS NOT DISTINCT FROM c."TenantId"
                  AND a."OwnerUserId" IS NULL
                  AND c."OwnerUserId" IS NOT NULL;

                UPDATE "ExpenseAuditLogs" a
                SET "OwnerUserId" = pm."OwnerUserId"
                FROM "ExpensePaymentMethods" pm
                WHERE a."EntityType" = 'ExpensePaymentMethod'
                  AND a."EntityId" = pm."Id"
                  AND a."TenantId" IS NOT DISTINCT FROM pm."TenantId"
                  AND a."OwnerUserId" IS NULL
                  AND pm."OwnerUserId" IS NOT NULL;

                UPDATE "ExpenseAuditLogs" a
                SET "OwnerUserId" = s."OwnerUserId"
                FROM "ExpenseSettings" s
                WHERE a."EntityType" = 'ExpenseSettings'
                  AND a."EntityId" = s."Id"
                  AND a."TenantId" IS NOT DISTINCT FROM s."TenantId"
                  AND a."OwnerUserId" IS NULL
                  AND s."OwnerUserId" IS NOT NULL;

                UPDATE "ExpenseAuditLogs" a
                SET "OwnerUserId" = NULLIF(TRIM(a."PerformedByUserId"), '')
                WHERE a."OwnerUserId" IS NULL
                  AND a."EntityType" IN ('Expense', 'RecurringExpense', 'ExpenseBudget')
                  AND NULLIF(TRIM(a."PerformedByUserId"), '') IS NOT NULL
                  AND LOWER(TRIM(a."PerformedByUserId")) <> 'system'
                  AND EXISTS (
                      SELECT 1 FROM "AspNetUsers" u
                      WHERE u."Id" = NULLIF(TRIM(a."PerformedByUserId"), '')
                  );
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenses_OwnerUserId",
                table: "RecurringExpenses",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenses_TenantId_OwnerUserId_IdempotencyKey",
                table: "RecurringExpenses",
                columns: new[] { "TenantId", "OwnerUserId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenses_TenantId_OwnerUserId_Status_NextDueDate",
                table: "RecurringExpenses",
                columns: new[] { "TenantId", "OwnerUserId", "Status", "NextDueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseSettings_OwnerUserId",
                table: "ExpenseSettings",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseSettings_TenantId_OwnerUserId",
                table: "ExpenseSettings",
                columns: new[] { "TenantId", "OwnerUserId" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_OwnerUserId",
                table: "Expenses",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_Tenant_Owner_Recurring_Period",
                table: "Expenses",
                columns: new[] { "TenantId", "OwnerUserId", "RecurringExpenseId", "RecurringPeriodKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"RecurringExpenseId\" IS NOT NULL AND \"RecurringPeriodKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_CategoryId",
                table: "Expenses",
                columns: new[] { "TenantId", "OwnerUserId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_ExpenseDate",
                table: "Expenses",
                columns: new[] { "TenantId", "OwnerUserId", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_IdempotencyKey",
                table: "Expenses",
                columns: new[] { "TenantId", "OwnerUserId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_PaymentMethodId",
                table: "Expenses",
                columns: new[] { "TenantId", "OwnerUserId", "PaymentMethodId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_Status",
                table: "Expenses",
                columns: new[] { "TenantId", "OwnerUserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentMethods_OwnerUserId",
                table: "ExpensePaymentMethods",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentMethods_TenantId_NormalizedName_Default",
                table: "ExpensePaymentMethods",
                columns: new[] { "TenantId", "NormalizedName" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NULL AND \"IsSystemDefault\" = true AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentMethods_TenantId_OwnerUserId_IsActive_SortOrd~",
                table: "ExpensePaymentMethods",
                columns: new[] { "TenantId", "OwnerUserId", "IsActive", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentMethods_TenantId_OwnerUserId_NormalizedName",
                table: "ExpensePaymentMethods",
                columns: new[] { "TenantId", "OwnerUserId", "NormalizedName" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseCategories_OwnerUserId",
                table: "ExpenseCategories",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseCategories_TenantId_NormalizedName_Default",
                table: "ExpenseCategories",
                columns: new[] { "TenantId", "NormalizedName" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NULL AND \"IsSystemDefault\" = true AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseCategories_TenantId_OwnerUserId_IsActive_SortOrder",
                table: "ExpenseCategories",
                columns: new[] { "TenantId", "OwnerUserId", "IsActive", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseCategories_TenantId_OwnerUserId_NormalizedName",
                table: "ExpenseCategories",
                columns: new[] { "TenantId", "OwnerUserId", "NormalizedName" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseBudgets_OwnerUserId",
                table: "ExpenseBudgets",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseBudgets_TenantId_OwnerUserId_CategoryId",
                table: "ExpenseBudgets",
                columns: new[] { "TenantId", "OwnerUserId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseBudgets_TenantId_OwnerUserId_IdempotencyKey",
                table: "ExpenseBudgets",
                columns: new[] { "TenantId", "OwnerUserId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseBudgets_TenantId_OwnerUserId_IsActive_StartDate_EndD~",
                table: "ExpenseBudgets",
                columns: new[] { "TenantId", "OwnerUserId", "IsActive", "StartDate", "EndDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseAuditLogs_OwnerUserId",
                table: "ExpenseAuditLogs",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseAuditLogs_TenantId_OwnerUserId_EntityType_EntityId",
                table: "ExpenseAuditLogs",
                columns: new[] { "TenantId", "OwnerUserId", "EntityType", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseAuditLogs_TenantId_OwnerUserId_TimestampUtc",
                table: "ExpenseAuditLogs",
                columns: new[] { "TenantId", "OwnerUserId", "TimestampUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseAttachments_OwnerUserId",
                table: "ExpenseAttachments",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseAttachments_TenantId_OwnerUserId_ExpenseId",
                table: "ExpenseAttachments",
                columns: new[] { "TenantId", "OwnerUserId", "ExpenseId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ExpenseAttachments_AspNetUsers_OwnerUserId",
                table: "ExpenseAttachments",
                column: "OwnerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpenseAuditLogs_AspNetUsers_OwnerUserId",
                table: "ExpenseAuditLogs",
                column: "OwnerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpenseBudgets_AspNetUsers_OwnerUserId",
                table: "ExpenseBudgets",
                column: "OwnerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpenseCategories_AspNetUsers_OwnerUserId",
                table: "ExpenseCategories",
                column: "OwnerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpensePaymentMethods_AspNetUsers_OwnerUserId",
                table: "ExpensePaymentMethods",
                column: "OwnerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_AspNetUsers_OwnerUserId",
                table: "Expenses",
                column: "OwnerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpenseSettings_AspNetUsers_OwnerUserId",
                table: "ExpenseSettings",
                column: "OwnerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringExpenses_AspNetUsers_OwnerUserId",
                table: "RecurringExpenses",
                column: "OwnerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExpenseAttachments_AspNetUsers_OwnerUserId",
                table: "ExpenseAttachments");

            migrationBuilder.DropForeignKey(
                name: "FK_ExpenseAuditLogs_AspNetUsers_OwnerUserId",
                table: "ExpenseAuditLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_ExpenseBudgets_AspNetUsers_OwnerUserId",
                table: "ExpenseBudgets");

            migrationBuilder.DropForeignKey(
                name: "FK_ExpenseCategories_AspNetUsers_OwnerUserId",
                table: "ExpenseCategories");

            migrationBuilder.DropForeignKey(
                name: "FK_ExpensePaymentMethods_AspNetUsers_OwnerUserId",
                table: "ExpensePaymentMethods");

            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_AspNetUsers_OwnerUserId",
                table: "Expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_ExpenseSettings_AspNetUsers_OwnerUserId",
                table: "ExpenseSettings");

            migrationBuilder.DropForeignKey(
                name: "FK_RecurringExpenses_AspNetUsers_OwnerUserId",
                table: "RecurringExpenses");

            migrationBuilder.DropIndex(
                name: "IX_RecurringExpenses_OwnerUserId",
                table: "RecurringExpenses");

            migrationBuilder.DropIndex(
                name: "IX_RecurringExpenses_TenantId_OwnerUserId_IdempotencyKey",
                table: "RecurringExpenses");

            migrationBuilder.DropIndex(
                name: "IX_RecurringExpenses_TenantId_OwnerUserId_Status_NextDueDate",
                table: "RecurringExpenses");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseSettings_OwnerUserId",
                table: "ExpenseSettings");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseSettings_TenantId_OwnerUserId",
                table: "ExpenseSettings");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_OwnerUserId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_Tenant_Owner_Recurring_Period",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_CategoryId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_ExpenseDate",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_IdempotencyKey",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_PaymentMethodId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_TenantId_OwnerUserId_Status",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePaymentMethods_OwnerUserId",
                table: "ExpensePaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePaymentMethods_TenantId_NormalizedName_Default",
                table: "ExpensePaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePaymentMethods_TenantId_OwnerUserId_IsActive_SortOrd~",
                table: "ExpensePaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePaymentMethods_TenantId_OwnerUserId_NormalizedName",
                table: "ExpensePaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseCategories_OwnerUserId",
                table: "ExpenseCategories");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseCategories_TenantId_NormalizedName_Default",
                table: "ExpenseCategories");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseCategories_TenantId_OwnerUserId_IsActive_SortOrder",
                table: "ExpenseCategories");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseCategories_TenantId_OwnerUserId_NormalizedName",
                table: "ExpenseCategories");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseBudgets_OwnerUserId",
                table: "ExpenseBudgets");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseBudgets_TenantId_OwnerUserId_CategoryId",
                table: "ExpenseBudgets");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseBudgets_TenantId_OwnerUserId_IdempotencyKey",
                table: "ExpenseBudgets");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseBudgets_TenantId_OwnerUserId_IsActive_StartDate_EndD~",
                table: "ExpenseBudgets");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseAuditLogs_OwnerUserId",
                table: "ExpenseAuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseAuditLogs_TenantId_OwnerUserId_EntityType_EntityId",
                table: "ExpenseAuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseAuditLogs_TenantId_OwnerUserId_TimestampUtc",
                table: "ExpenseAuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseAttachments_OwnerUserId",
                table: "ExpenseAttachments");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseAttachments_TenantId_OwnerUserId_ExpenseId",
                table: "ExpenseAttachments");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "RecurringExpenses");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "ExpenseSettings");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "ExpensePaymentMethods");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "ExpenseCategories");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "ExpenseBudgets");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "ExpenseAuditLogs");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "ExpenseAttachments");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenses_TenantId_IdempotencyKey",
                table: "RecurringExpenses",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenses_TenantId_Status_NextDueDate",
                table: "RecurringExpenses",
                columns: new[] { "TenantId", "Status", "NextDueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseSettings_TenantId",
                table: "ExpenseSettings",
                column: "TenantId",
                unique: true,
                filter: "\"TenantId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_CategoryId",
                table: "Expenses",
                columns: new[] { "TenantId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_IdempotencyKey",
                table: "Expenses",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_PaymentMethodId",
                table: "Expenses",
                columns: new[] { "TenantId", "PaymentMethodId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_RecurringExpenseId_RecurringPeriodKey",
                table: "Expenses",
                columns: new[] { "TenantId", "RecurringExpenseId", "RecurringPeriodKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"RecurringExpenseId\" IS NOT NULL AND \"RecurringPeriodKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_TenantId_Status",
                table: "Expenses",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentMethods_TenantId_IsActive_SortOrder",
                table: "ExpensePaymentMethods",
                columns: new[] { "TenantId", "IsActive", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentMethods_TenantId_NormalizedName",
                table: "ExpensePaymentMethods",
                columns: new[] { "TenantId", "NormalizedName" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseCategories_TenantId_IsActive_SortOrder",
                table: "ExpenseCategories",
                columns: new[] { "TenantId", "IsActive", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseCategories_TenantId_NormalizedName",
                table: "ExpenseCategories",
                columns: new[] { "TenantId", "NormalizedName" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseBudgets_TenantId_CategoryId",
                table: "ExpenseBudgets",
                columns: new[] { "TenantId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseBudgets_TenantId_IdempotencyKey",
                table: "ExpenseBudgets",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true,
                filter: "\"TenantId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseBudgets_TenantId_IsActive_StartDate_EndDate",
                table: "ExpenseBudgets",
                columns: new[] { "TenantId", "IsActive", "StartDate", "EndDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseAuditLogs_TenantId_EntityType_EntityId",
                table: "ExpenseAuditLogs",
                columns: new[] { "TenantId", "EntityType", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseAuditLogs_TenantId_TimestampUtc",
                table: "ExpenseAuditLogs",
                columns: new[] { "TenantId", "TimestampUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseAttachments_TenantId_ExpenseId",
                table: "ExpenseAttachments",
                columns: new[] { "TenantId", "ExpenseId" });
        }
    }
}
