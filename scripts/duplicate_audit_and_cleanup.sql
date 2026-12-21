-- ============================================================================
-- Sales & Inventory Management System — Duplicate Audit & Safe Cleanup Script
-- Target: PostgreSQL 16+ / 17+ / 18+
--
-- SAFETY NOTES:
--   1. Always take a pg_dump backup before running any write statements.
--   2. Section A (AUDIT) is 100% read-only and safe to run anytime.
--   3. Section B (CLEANUP TEMPLATE) runs inside BEGIN ... ROLLBACK by default
--      so you can inspect affected row counts before changing ROLLBACK to COMMIT.
--   4. NEVER delete distinct business products that merely share a legacy
--      case-insensitive SKU (specifically tenant 2beebebb-5886-445f-9d24-4c27c0a70f7f:
--      BO-002 "BOLS CREME" vs Bo-002 "Bottega", CH-001 "Chivas Regal 15Y" vs
--      Ch-001 "Chivas Regal 0.5 L").
-- ============================================================================

-- ============================================================================
-- SECTION A: READ-ONLY DUPLICATE AUDIT (ALL MODULES)
-- ============================================================================

-- A1. Product Categories (active, tenant-scoped, case-insensitive trimmed name)
SELECT "TenantId", LOWER(BTRIM("Name")) AS norm_name, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "Categories"
WHERE "IsDeleted" = false
GROUP BY "TenantId", LOWER(BTRIM("Name"))
HAVING COUNT(*) > 1;

-- A2. Bottle Types (active, tenant-scoped, case-insensitive trimmed name)
SELECT "TenantId", LOWER(BTRIM("Name")) AS norm_name, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "BottleTypes"
WHERE "IsDeleted" = false
GROUP BY "TenantId", LOWER(BTRIM("Name"))
HAVING COUNT(*) > 1;

-- A3. Products — Case-Insensitive SKU collisions (inspect business details before touching!)
SELECT p."TenantId", LOWER(BTRIM(p."SKU")) AS norm_sku, COUNT(*) AS dup_count,
       ARRAY_AGG(p."Id" || ' | ' || p."SKU" || ' | ' || p."Name" || ' | stock=' || p."QuantityInStock"
                 ORDER BY p."CreatedAt", p."Id") AS items
FROM "Products" p
WHERE p."IsDeleted" = false
GROUP BY p."TenantId", LOWER(BTRIM(p."SKU"))
HAVING COUNT(*) > 1;

-- A4. Products — Case-Insensitive Barcode collisions
SELECT "TenantId", LOWER(BTRIM("Barcode")) AS norm_barcode, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "Products"
WHERE "IsDeleted" = false AND "Barcode" IS NOT NULL AND BTRIM("Barcode") <> ''
GROUP BY "TenantId", LOWER(BTRIM("Barcode"))
HAVING COUNT(*) > 1;

-- A5. Product Variants — Case-Insensitive SKU / Barcode collisions
SELECT "TenantId", LOWER(BTRIM("SKU")) AS norm_sku, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "ProductVariants"
WHERE "IsDeleted" = false
GROUP BY "TenantId", LOWER(BTRIM("SKU"))
HAVING COUNT(*) > 1;

SELECT "TenantId", LOWER(BTRIM("Barcode")) AS norm_barcode, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "ProductVariants"
WHERE "IsDeleted" = false AND "Barcode" IS NOT NULL AND BTRIM("Barcode") <> ''
GROUP BY "TenantId", LOWER(BTRIM("Barcode"))
HAVING COUNT(*) > 1;

-- A6. Customers — Tenant-scoped Email & PhoneNumber collisions
SELECT "TenantId", LOWER(BTRIM("Email")) AS norm_email, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "Customers"
WHERE "IsDeleted" = false AND "Email" IS NOT NULL AND BTRIM("Email") <> ''
GROUP BY "TenantId", LOWER(BTRIM("Email"))
HAVING COUNT(*) > 1;

SELECT "TenantId", LOWER(BTRIM("PhoneNumber")) AS norm_phone, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "Customers"
WHERE "IsDeleted" = false AND "PhoneNumber" IS NOT NULL AND BTRIM("PhoneNumber") <> ''
GROUP BY "TenantId", LOWER(BTRIM("PhoneNumber"))
HAVING COUNT(*) > 1;

-- A7. Suppliers — Tenant-scoped Email & PhoneNumber collisions
SELECT "TenantId", LOWER(BTRIM("Email")) AS norm_email, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "Suppliers"
WHERE "IsDeleted" = false AND "Email" IS NOT NULL AND BTRIM("Email") <> ''
GROUP BY "TenantId", LOWER(BTRIM("Email"))
HAVING COUNT(*) > 1;

SELECT "TenantId", LOWER(BTRIM("PhoneNumber")) AS norm_phone, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "Suppliers"
WHERE "IsDeleted" = false AND "PhoneNumber" IS NOT NULL AND BTRIM("PhoneNumber") <> ''
GROUP BY "TenantId", LOWER(BTRIM("PhoneNumber"))
HAVING COUNT(*) > 1;

-- A8. Expense Categories (shared defaults, user customs, and cross-collisions vs shared defaults)
SELECT "TenantId", LOWER(BTRIM("Name")) AS norm_name, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "ExpenseCategories"
WHERE "IsDeleted" = false AND "OwnerUserId" IS NULL AND "IsSystemDefault" = true
GROUP BY "TenantId", LOWER(BTRIM("Name"))
HAVING COUNT(*) > 1;

SELECT "TenantId", "OwnerUserId", LOWER(BTRIM("Name")) AS norm_name, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "ExpenseCategories"
WHERE "IsDeleted" = false AND "OwnerUserId" IS NOT NULL
GROUP BY "TenantId", "OwnerUserId", LOWER(BTRIM("Name"))
HAVING COUNT(*) > 1;

SELECT u."TenantId", u."OwnerUserId", u."Name" AS custom_name, u."Id" AS custom_id, d."Id" AS default_id
FROM "ExpenseCategories" u
INNER JOIN "ExpenseCategories" d
  ON d."TenantId" = u."TenantId"
 AND d."OwnerUserId" IS NULL
 AND d."IsSystemDefault" = true
 AND d."IsDeleted" = false
 AND LOWER(BTRIM(d."Name")) = LOWER(BTRIM(u."Name"))
WHERE u."IsDeleted" = false AND u."OwnerUserId" IS NOT NULL;

-- A9. Expense Payment Methods (shared defaults, user customs, and cross-collisions vs shared defaults)
SELECT "TenantId", LOWER(BTRIM("Name")) AS norm_name, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "ExpensePaymentMethods"
WHERE "IsDeleted" = false AND "OwnerUserId" IS NULL AND "IsSystemDefault" = true
GROUP BY "TenantId", LOWER(BTRIM("Name"))
HAVING COUNT(*) > 1;

SELECT "TenantId", "OwnerUserId", LOWER(BTRIM("Name")) AS norm_name, COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "ExpensePaymentMethods"
WHERE "IsDeleted" = false AND "OwnerUserId" IS NOT NULL
GROUP BY "TenantId", "OwnerUserId", LOWER(BTRIM("Name"))
HAVING COUNT(*) > 1;

-- A10. Expenses — IdempotencyKey & Recurring Period collisions
SELECT "TenantId", "OwnerUserId", "IdempotencyKey", COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "Expenses"
WHERE "IdempotencyKey" IS NOT NULL AND BTRIM("IdempotencyKey") <> ''
GROUP BY "TenantId", "OwnerUserId", "IdempotencyKey"
HAVING COUNT(*) > 1;

SELECT "TenantId", "OwnerUserId", "RecurringExpenseId", "RecurringPeriodKey", COUNT(*) AS dup_count,
       ARRAY_AGG("Id" ORDER BY "CreatedAt", "Id") AS ids
FROM "Expenses"
WHERE "IsDeleted" = false
  AND "RecurringExpenseId" IS NOT NULL
  AND "RecurringPeriodKey" IS NOT NULL
GROUP BY "TenantId", "OwnerUserId", "RecurringExpenseId", "RecurringPeriodKey"
HAVING COUNT(*) > 1;

-- A11. Sales & Purchases — IdempotencyKey collisions
SELECT "TenantId", "IdempotencyKey", COUNT(*) AS dup_count
FROM "Sales"
WHERE "IdempotencyKey" IS NOT NULL AND BTRIM("IdempotencyKey") <> ''
GROUP BY "TenantId", "IdempotencyKey"
HAVING COUNT(*) > 1;

SELECT "TenantId", "IdempotencyKey", COUNT(*) AS dup_count
FROM "Purchases"
WHERE "IdempotencyKey" IS NOT NULL AND BTRIM("IdempotencyKey") <> ''
GROUP BY "TenantId", "IdempotencyKey"
HAVING COUNT(*) > 1;

-- A12. Notifications — Exact duplicate bursts (audit only; keep unless confirmed safe)
SELECT "TenantId", "UserId", "Title", "Message", "RelatedEntityId", COUNT(*) AS dup_count,
       MIN("CreatedAt") AS first_seen, MAX("CreatedAt") AS last_seen
FROM "Notifications"
WHERE "IsDeleted" = false
GROUP BY "TenantId", "UserId", "Title", "Message", "RelatedEntityId"
HAVING COUNT(*) > 1
ORDER BY dup_count DESC;

-- ============================================================================
-- SECTION B: SAFE TRANSACTION-PROTECTED CLEANUP TEMPLATE
-- Defaults to ROLLBACK. Review counts carefully before changing to COMMIT.
-- Only cleans unambiguous duplicate metadata rows while remapping FKs cleanly.
-- Does NOT touch Products, Sales, Purchases, or Expenses business amounts.
-- ============================================================================

BEGIN;

-- B1. Merge duplicate active Categories within the same tenant (preserving Products FK)
WITH ranked AS (
    SELECT "Id",
           "TenantId",
           LOWER(BTRIM("Name")) AS norm_name,
           FIRST_VALUE("Id") OVER (
               PARTITION BY "TenantId", LOWER(BTRIM("Name"))
               ORDER BY "CreatedAt" ASC, "Id" ASC
           ) AS keep_id,
           ROW_NUMBER() OVER (
               PARTITION BY "TenantId", LOWER(BTRIM("Name"))
               ORDER BY "CreatedAt" ASC, "Id" ASC
           ) AS rn
    FROM "Categories"
    WHERE "IsDeleted" = false AND "TenantId" IS NOT NULL
),
dups AS (
    SELECT "Id" AS dup_id, keep_id, "TenantId"
    FROM ranked
    WHERE rn > 1
),
remapped_products AS (
    UPDATE "Products" p
    SET "CategoryId" = d.keep_id,
        "UpdatedAt" = NOW()
    FROM dups d
    WHERE p."TenantId" = d."TenantId" AND p."CategoryId" = d.dup_id
    RETURNING p."Id"
)
UPDATE "Categories" c
SET "IsDeleted" = true,
    "DeletedAt" = NOW()
FROM dups d
WHERE c."Id" = d.dup_id;

-- B2. Merge duplicate shared default ExpenseCategories (preserving Expense/Recurring/Budget FKs)
WITH ranked AS (
    SELECT "Id",
           "TenantId",
           FIRST_VALUE("Id") OVER (
               PARTITION BY "TenantId", LOWER(BTRIM("Name"))
               ORDER BY "CreatedAt" ASC, "Id" ASC
           ) AS keep_id,
           ROW_NUMBER() OVER (
               PARTITION BY "TenantId", LOWER(BTRIM("Name"))
               ORDER BY "CreatedAt" ASC, "Id" ASC
           ) AS rn
    FROM "ExpenseCategories"
    WHERE "IsDeleted" = false
      AND "TenantId" IS NOT NULL
      AND "OwnerUserId" IS NULL
      AND "IsSystemDefault" = true
),
dups AS (
    SELECT "Id" AS dup_id, keep_id, "TenantId" FROM ranked WHERE rn > 1
),
r_exp AS (
    UPDATE "Expenses" e SET "CategoryId" = d.keep_id, "UpdatedAt" = NOW()
    FROM dups d WHERE e."TenantId" = d."TenantId" AND e."CategoryId" = d.dup_id
),
r_rec AS (
    UPDATE "RecurringExpenses" r SET "CategoryId" = d.keep_id, "UpdatedAt" = NOW()
    FROM dups d WHERE r."TenantId" = d."TenantId" AND r."CategoryId" = d.dup_id
),
r_bud AS (
    UPDATE "ExpenseBudgets" b SET "CategoryId" = d.keep_id, "UpdatedAt" = NOW()
    FROM dups d WHERE b."TenantId" = d."TenantId" AND b."CategoryId" = d.dup_id
)
UPDATE "ExpenseCategories" ec
SET "IsDeleted" = true,
    "DeletedAt" = NOW(),
    "UpdatedAt" = NOW()
FROM dups d
WHERE ec."Id" = d.dup_id;

-- B3. Merge duplicate shared default ExpensePaymentMethods
WITH ranked AS (
    SELECT "Id",
           "TenantId",
           FIRST_VALUE("Id") OVER (
               PARTITION BY "TenantId", LOWER(BTRIM("Name"))
               ORDER BY "CreatedAt" ASC, "Id" ASC
           ) AS keep_id,
           ROW_NUMBER() OVER (
               PARTITION BY "TenantId", LOWER(BTRIM("Name"))
               ORDER BY "CreatedAt" ASC, "Id" ASC
           ) AS rn
    FROM "ExpensePaymentMethods"
    WHERE "IsDeleted" = false
      AND "TenantId" IS NOT NULL
      AND "OwnerUserId" IS NULL
      AND "IsSystemDefault" = true
),
dups AS (
    SELECT "Id" AS dup_id, keep_id, "TenantId" FROM ranked WHERE rn > 1
),
r_exp AS (
    UPDATE "Expenses" e SET "PaymentMethodId" = d.keep_id, "UpdatedAt" = NOW()
    FROM dups d WHERE e."TenantId" = d."TenantId" AND e."PaymentMethodId" = d.dup_id
),
r_rec AS (
    UPDATE "RecurringExpenses" r SET "PaymentMethodId" = d.keep_id, "UpdatedAt" = NOW()
    FROM dups d WHERE r."TenantId" = d."TenantId" AND r."PaymentMethodId" = d.dup_id
)
UPDATE "ExpensePaymentMethods" pm
SET "IsDeleted" = true,
    "DeletedAt" = NOW(),
    "UpdatedAt" = NOW()
FROM dups d
WHERE pm."Id" = d.dup_id;

-- B4. Optional notification duplicate collapse (commented out by default — review A12 first)
-- WITH ranked_notif AS (
--     SELECT "Id",
--            ROW_NUMBER() OVER (
--                PARTITION BY "TenantId", "UserId", "Title", "Message", "RelatedEntityId",
--                             DATE_TRUNC('minute', "CreatedAt")
--                ORDER BY "CreatedAt" ASC, "Id" ASC
--            ) AS rn
--     FROM "Notifications"
--     WHERE "IsDeleted" = false
-- )
-- UPDATE "Notifications" n
-- SET "IsDeleted" = true
-- FROM ranked_notif r
-- WHERE n."Id" = r."Id" AND r.rn > 1;

-- Safety default: roll back until you have verified affected rows!
ROLLBACK;
-- COMMIT;

