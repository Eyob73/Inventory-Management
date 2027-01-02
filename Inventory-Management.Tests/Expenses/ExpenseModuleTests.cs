using System.Security.Claims;
using System.Text;
using FluentValidation;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Application.Services.Expenses;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Entities.Expenses;
using Inventory_Management.Domain.Enums;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Persistence.Repositories.Expenses;
using Inventory_Management.Infrastructure.Services.Expenses;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Moq;
using Xunit;

namespace Inventory_Management.Tests.Expenses;

public class ExpenseModuleTests : IDisposable
{
    private readonly string _tempDir;
    private readonly Guid _tenantA = Guid.NewGuid();
    private readonly Guid _tenantB = Guid.NewGuid();

    public ExpenseModuleTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"inv_exp_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    private sealed class TestTenant(Guid? initial) : ICurrentTenant
    {
        public Guid? TenantId { get; private set; } = initial;
        public void SetTenant(Guid tenantId) => TenantId = tenantId;
    }

    private sealed class TestOwner(string? initial) : ICurrentExpenseOwner
    {
        public string? UserId { get; private set; } = initial;
        public void SetOwner(string userId) => UserId = userId;
    }

    private sealed record Fixture(
        AppDbContext Db,
        TestTenant Tenant,
        TestOwner Owner,
        ExpenseDefaultSeederService Seeder,
        ExpenseAuditService Audit,
        ExpenseSettingsService Settings,
        ExpenseCategoryService Categories,
        ExpensePaymentMethodService Methods,
        ExpenseBudgetService Budgets,
        ExpenseService Expenses,
        RecurringExpenseService Recurring,
        ExpenseReportService Reports);

    private Fixture CreateFixture(string dbName, Guid? tenantId, string? ownerUserId = null)
    {
        var tenant = new TestTenant(tenantId);
        var owner = new TestOwner(ownerUserId);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        var db = new AppDbContext(options, tenant, owner);
        var uow = new ExpenseUnitOfWork(db);

        var catRepo = new ExpenseRepository<ExpenseCategory>(db);
        var pmRepo = new ExpenseRepository<ExpensePaymentMethod>(db);
        var expRepo = new ExpenseRepository<Expense>(db);
        var attRepo = new ExpenseRepository<ExpenseAttachment>(db);
        var recRepo = new ExpenseRepository<RecurringExpense>(db);
        var budRepo = new ExpenseRepository<ExpenseBudget>(db);
        var audRepo = new ExpenseRepository<ExpenseAuditLog>(db);
        var setRepo = new ExpenseRepository<ExpenseSettings>(db);

        var env = new Mock<IHostEnvironment>();
        env.SetupGet(e => e.ContentRootPath).Returns(_tempDir);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Expenses:StorageProvider"] = "local"
            })
            .Build();
        var storage = new ExpenseAttachmentStorageService(config, env.Object);

        var seeder = new ExpenseDefaultSeederService(catRepo, pmRepo, setRepo, uow);
        var audit = new ExpenseAuditService(audRepo, uow, tenant);
        var settings = new ExpenseSettingsService(setRepo, seeder, audit, uow, tenant);
        var categories = new ExpenseCategoryService(catRepo, expRepo, recRepo, budRepo, seeder, audit, uow, tenant);
        var methods = new ExpensePaymentMethodService(pmRepo, expRepo, recRepo, seeder, audit, uow, tenant);
        var budgets = new ExpenseBudgetService(budRepo, expRepo, catRepo, setRepo, audit, uow, tenant);
        var expenses = new ExpenseService(expRepo, catRepo, pmRepo, attRepo, recRepo, setRepo, storage, seeder, budgets, audit, uow, tenant);
        var recurring = new RecurringExpenseService(recRepo, expRepo, catRepo, pmRepo, audit, uow, tenant);
        var reports = new ExpenseReportService(expRepo, setRepo, budgets, audit, tenant);

        return new Fixture(db, tenant, owner, seeder, audit, settings, categories, methods, budgets, expenses, recurring, reports);
    }

    private ExpenseAuthorizationHelper.ExpenseUserContext MakeUser(string userId, string role, Guid? tenantId)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Name, userId),
            new(ClaimTypes.Role, role)
        };
        if (tenantId.HasValue)
            claims.Add(new Claim("TenantId", tenantId.Value.ToString()));
        return ExpenseAuthorizationHelper.BuildUserContext(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }

    [Fact]
    public async Task Defaults_Seeds18ReadOnlyCategoriesAnd8ReadOnlyMethods_Idempotently()
    {
        var userA = MakeUser("user-a", "Sales", _tenantA);
        var fx = CreateFixture(nameof(Defaults_Seeds18ReadOnlyCategoriesAnd8ReadOnlyMethods_Idempotently), _tenantA, userA.UserId);
        var cats1 = await fx.Categories.GetAllAsync(userA);
        var cats2 = await fx.Categories.GetAllAsync(userA);
        var methods = await fx.Methods.GetAllAsync(userA);

        Assert.Equal(18, cats1.Count);
        Assert.Equal(18, cats2.Count);
        Assert.Equal(8, methods.Count);
        Assert.All(cats1, c => Assert.True(c.IsSystemDefault));
        Assert.All(methods, m => Assert.True(m.IsSystemDefault));

        // Shared read-only defaults cannot be modified, toggled, or deleted
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            fx.Categories.UpdateAsync(cats1[0].Id, new SaveExpenseCategoryDto { Name = "Hacked" }, userA));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            fx.Categories.ToggleActiveAsync(cats1[0].Id, userA));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            fx.Categories.DeleteAsync(cats1[0].Id, userA));
    }

    [Fact]
    public async Task ExpenseCrud_AuditHistory_AndValidation_WorkCorrectly()
    {
        var admin = MakeUser("admin-1", "Admin", _tenantA);
        var fx = CreateFixture(nameof(ExpenseCrud_AuditHistory_AndValidation_WorkCorrectly), _tenantA, admin.UserId);
        var cats = await fx.Categories.GetAllAsync(admin);
        var methods = await fx.Methods.GetAllAsync(admin);

        await Assert.ThrowsAsync<ValidationException>(() => fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Invalid",
            Amount = 0m,
            ExpenseDate = DateTime.UtcNow
        }, admin));

        var created = await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Monthly Office Rent",
            Amount = 15000.50m,
            ExpenseDate = DateTime.UtcNow.Date,
            CategoryId = cats.First(c => c.Name == "Rent").Id,
            PaymentMethodId = methods.First(m => m.Name == "Bank Transfer").Id,
            PaymentReference = "TXN-12345",
            VendorName = "Landlord PLC",
            PaidTo = "Property Manager"
        }, admin);

        Assert.Equal(15000.50m, created.Amount);
        Assert.Equal(ExpenseStatus.Paid, created.Status);

        var updated = await fx.Expenses.UpdateAsync(created.Id, new UpdateExpenseDto
        {
            Title = "Monthly Office Rent (Revised)",
            Amount = 16000m,
            ExpenseDate = created.ExpenseDate,
            CategoryId = created.CategoryId,
            PaymentMethodId = created.PaymentMethodId,
            Status = ExpenseStatus.Paid
        }, admin);

        Assert.NotNull(updated);
        Assert.Equal(16000m, updated!.Amount);

        var deleted = await fx.Expenses.DeleteAsync(created.Id, admin);
        Assert.True(deleted);
        Assert.Null(await fx.Expenses.GetByIdAsync(created.Id, admin));

        var logs = await fx.Audit.GetLogsAsync(admin, "Expense", created.Id);
        Assert.Equal(3, logs.TotalCount);
    }

    [Fact]
    public async Task SameTenant_CompleteUserLevelIsolation_BlocksEvenAdminFromViewingOtherUsersData()
    {
        var dbName = nameof(SameTenant_CompleteUserLevelIsolation_BlocksEvenAdminFromViewingOtherUsersData);
        var userA = MakeUser("user-a", "Sales", _tenantA);
        var userB = MakeUser("user-b", "Admin", _tenantA); // Admin in SAME tenant must NOT access User A's records!

        var fxA = CreateFixture(dbName, _tenantA, userA.UserId);
        var catA = await fxA.Categories.CreateAsync(new SaveExpenseCategoryDto { Name = "Personal Gym" }, userA);
        var pmA = await fxA.Methods.CreateAsync(new SaveExpensePaymentMethodDto { Name = "Personal Wallet" }, userA);
        var recA = await fxA.Recurring.CreateAsync(new SaveRecurringExpenseDto
        {
            Title = "User A Subscription",
            ExpectedAmount = 500m,
            StartDate = DateTime.UtcNow.Date,
            CategoryId = catA.Id,
            PaymentMethodId = pmA.Id
        }, userA);
        var budA = await fxA.Budgets.CreateAsync(new SaveExpenseBudgetDto
        {
            Name = "User A Budget",
            CategoryId = catA.Id,
            Amount = 2000m,
            StartDate = DateTime.UtcNow.Date.AddDays(-5),
            EndDate = DateTime.UtcNow.Date.AddDays(25)
        }, userA);
        var expA = await fxA.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "User A Private Expense",
            Amount = 1234m,
            ExpenseDate = DateTime.UtcNow.Date,
            CategoryId = catA.Id,
            PaymentMethodId = pmA.Id
        }, userA);
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF\n");
        var formFile = new FormFile(new MemoryStream(pdfBytes), 0, pdfBytes.Length, "file", "a-receipt.pdf")
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/pdf"
        };
        var attA = await fxA.Expenses.UploadAttachmentAsync(expA.Id, formFile, userA);

        // User B (Admin in the SAME tenant!)
        var fxB = CreateFixture(dbName, _tenantA, userB.UserId);

        // 1-5: Expense list, get by ID, edit, delete, mark-paid all blocked
        Assert.Empty((await fxB.Expenses.GetPagedAsync(new ExpenseQueryDto(), userB)).Items);
        Assert.Null(await fxB.Expenses.GetByIdAsync(expA.Id, userB));
        Assert.Null(await fxB.Expenses.UpdateAsync(expA.Id, new UpdateExpenseDto { Title = "Hijack", Amount = 1m, ExpenseDate = DateTime.UtcNow }, userB));
        Assert.False(await fxB.Expenses.DeleteAsync(expA.Id, userB));
        Assert.Null(await fxB.Expenses.MarkPaidAsync(expA.Id, new MarkExpensePaidDto(), userB));

        // 6: Categories & payment methods isolated — User B can ALSO create same-named custom category!
        var catsB = await fxB.Categories.GetAllAsync(userB);
        Assert.DoesNotContain(catsB, c => c.Id == catA.Id);
        Assert.Null(await fxB.Categories.GetByIdAsync(catA.Id, userB));
        Assert.Null(await fxB.Categories.UpdateAsync(catA.Id, new SaveExpenseCategoryDto { Name = "Hijack" }, userB));
        Assert.False(await fxB.Categories.DeleteAsync(catA.Id, userB));
        var catB = await fxB.Categories.CreateAsync(new SaveExpenseCategoryDto { Name = "Personal Gym" }, userB);
        Assert.NotEqual(catA.Id, catB.Id);

        var methodsB = await fxB.Methods.GetAllAsync(userB);
        Assert.DoesNotContain(methodsB, m => m.Id == pmA.Id);
        Assert.Null(await fxB.Methods.UpdateAsync(pmA.Id, new SaveExpensePaymentMethodDto { Name = "Hijack" }, userB));

        // Cannot link new expense to another user's custom category or payment method!
        await Assert.ThrowsAsync<ArgumentException>(() => fxB.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Ref Leak",
            Amount = 10m,
            ExpenseDate = DateTime.UtcNow,
            CategoryId = catA.Id
        }, userB));
        await Assert.ThrowsAsync<ArgumentException>(() => fxB.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Ref Leak 2",
            Amount = 10m,
            ExpenseDate = DateTime.UtcNow,
            PaymentMethodId = pmA.Id
        }, userB));

        // 7-8: Budgets & recurring templates isolated
        Assert.Empty(await fxB.Budgets.GetAllAsync(userB));
        Assert.Null(await fxB.Budgets.GetByIdAsync(budA.Id, userB));
        Assert.False(await fxB.Budgets.DeleteAsync(budA.Id, userB));
        Assert.Empty((await fxB.Recurring.GetPagedAsync(userB, null, null, null, null)).Items);
        Assert.Null(await fxB.Recurring.GetByIdAsync(recA.Id, userB));
        Assert.False(await fxB.Recurring.DeleteAsync(recA.Id, userB));

        // 9: Attachments isolated
        Assert.Empty(await fxB.Expenses.GetAttachmentsAsync(expA.Id, userB));
        Assert.Null(await fxB.Expenses.DownloadAttachmentAsync(expA.Id, attA.Id, userB));
        Assert.False(await fxB.Expenses.DeleteAttachmentAsync(expA.Id, attA.Id, userB));

        // 10-11: Dashboard, Reports, Audit logs, Settings isolated
        var dashB = await fxB.Expenses.GetDashboardAsync("this_month", null, null, userB);
        Assert.Equal(0m, dashB.TotalExpensesAllTime);
        Assert.Empty(dashB.RecentExpenses);
        var repB = await fxB.Reports.GenerateReportAsync(new ExpenseReportQueryDto { ReportType = "monthly" }, userB);
        Assert.Equal(0m, repB.TotalAmount);
        var logsB = await fxB.Audit.GetLogsAsync(userB);
        Assert.Equal(1, logsB.TotalCount); // Only User B's own 'Personal Gym' category creation
        Assert.Equal(catB.Id, Assert.Single(logsB.Items).EntityId);
        Assert.DoesNotContain(logsB.Items, l => l.EntityId == expA.Id || l.EntityId == catA.Id || l.EntityId == pmA.Id || l.EntityId == budA.Id || l.EntityId == recA.Id);

        await fxA.Settings.UpdateSettingsAsync(new UpdateExpenseSettingsDto { CurrencyCode = "USD", DefaultWarningThresholdPercent = 70, DefaultCriticalThresholdPercent = 85 }, userA);
        var settingsB = await fxB.Settings.GetSettingsAsync(userB);
        Assert.Equal("ETB", settingsB.CurrencyCode);

        // 12: DbContext SaveChangesAsync rejects spoofed OwnerUserId directly!
        fxB.Db.Expenses.Add(new Expense
        {
            TenantId = _tenantA,
            OwnerUserId = userA.UserId, // Attempted ownership spoof!
            Title = "Spoofed Expense",
            Amount = 999m,
            ExpenseDate = DateTime.UtcNow
        });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => fxB.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task Category_DeletionBlockedWhenReferenced_DeactivationAllowed()
    {
        var user = MakeUser("user-1", "Sales", _tenantA);
        var fx = CreateFixture(nameof(Category_DeletionBlockedWhenReferenced_DeactivationAllowed), _tenantA, user.UserId);

        var custom = await fx.Categories.CreateAsync(new SaveExpenseCategoryDto
        {
            Name = "Legal Fees",
            Icon = "gavel",
            Color = "#334155"
        }, user);

        await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Contract Review",
            Amount = 3500m,
            ExpenseDate = DateTime.UtcNow,
            CategoryId = custom.Id
        }, user);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fx.Categories.DeleteAsync(custom.Id, user));

        var toggled = await fx.Categories.ToggleActiveAsync(custom.Id, user);
        Assert.NotNull(toggled);
        Assert.False(toggled!.IsActive);
    }

    [Fact]
    public async Task RecurringExpenses_PreservesOwner_SkipsOrphans_PreventsDuplicates()
    {
        var dbName = nameof(RecurringExpenses_PreservesOwner_SkipsOrphans_PreventsDuplicates);
        var userA = MakeUser("user-a", "Sales", _tenantA);
        var fxA = CreateFixture(dbName, _tenantA, userA.UserId);
        var start = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);

        await fxA.Recurring.CreateAsync(new SaveRecurringExpenseDto
        {
            Title = "Fiber Internet",
            ExpectedAmount = 2500m,
            Frequency = RecurrenceFrequency.Monthly,
            IntervalCount = 1,
            StartDate = start,
            AutoGenerate = true,
            AutoMarkPaid = false,
            CatchUpMissedPeriods = true
        }, userA);

        // Insert an orphaned legacy template with NULL owner — scheduler MUST skip it!
        var fxSys = CreateFixture(dbName, _tenantA, null);
        fxSys.Db.RecurringExpenses.Add(new RecurringExpense
        {
            TenantId = _tenantA,
            OwnerUserId = null,
            Title = "Orphaned Template",
            ExpectedAmount = 9999m,
            Frequency = RecurrenceFrequency.Monthly,
            StartDate = start,
            NextDueDate = start,
            AutoGenerate = true,
            Status = RecurringExpenseStatus.Active
        });
        await fxSys.Db.SaveChangesAsync();

        var firstRun = await fxSys.Recurring.ProcessDueForTenantAsync(_tenantA, new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc), null);
        Assert.Equal(3, firstRun.GeneratedExpensesCount);
        Assert.All(firstRun.GeneratedExpenses, e =>
        {
            Assert.Equal(ExpenseStatus.Unpaid, e.Status);
            Assert.Equal(userA.UserId, e.CreatedByUserId);
        });

        var secondRun = await fxSys.Recurring.ProcessDueForTenantAsync(_tenantA, new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc), null);
        Assert.Equal(0, secondRun.GeneratedExpensesCount);
    }

    [Fact]
    public async Task Budgets_CalculatesThresholds_AndExcludesUnrecordedRecurringTemplates()
    {
        var user = MakeUser("user-1", "Manager", _tenantA);
        var fx = CreateFixture(nameof(Budgets_CalculatesThresholds_AndExcludesUnrecordedRecurringTemplates), _tenantA, user.UserId);
        var cat = (await fx.Categories.GetAllAsync(user)).First(c => c.Name == "Fuel");
        var monthStart = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var monthEnd = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);

        await fx.Recurring.CreateAsync(new SaveRecurringExpenseDto
        {
            Title = "Planned Fuel Plan",
            ExpectedAmount = 50000m,
            CategoryId = cat.Id,
            StartDate = monthStart,
            AutoGenerate = false
        }, user);

        var budget = await fx.Budgets.CreateAsync(new SaveExpenseBudgetDto
        {
            Name = "Fuel December",
            CategoryId = cat.Id,
            PeriodType = BudgetPeriodType.Monthly,
            Amount = 1000m,
            StartDate = monthStart,
            EndDate = monthEnd,
            WarningThresholdPercent = 75m,
            CriticalThresholdPercent = 90m
        }, user);

        Assert.Equal(0m, budget.ActualSpent);
        Assert.Equal(BudgetAlertLevel.Normal, budget.AlertLevel);

        await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Fuel 1", Amount = 750m, ExpenseDate = monthStart.AddDays(1), CategoryId = cat.Id }, user);
        Assert.Equal(BudgetAlertLevel.Warning, (await fx.Budgets.GetByIdAsync(budget.Id, user))!.AlertLevel);

        await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Fuel 2", Amount = 160m, ExpenseDate = monthStart.AddDays(2), CategoryId = cat.Id }, user);
        Assert.Equal(BudgetAlertLevel.Critical, (await fx.Budgets.GetByIdAsync(budget.Id, user))!.AlertLevel);

        await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Fuel 3", Amount = 200m, ExpenseDate = monthStart.AddDays(3), CategoryId = cat.Id }, user);
        var exceeded = await fx.Budgets.GetByIdAsync(budget.Id, user);
        Assert.Equal(BudgetAlertLevel.Exceeded, exceeded!.AlertLevel);
        Assert.Equal(-110m, exceeded.RemainingAmount);
    }

    [Fact]
    public async Task CrossTenantIsolation_BlocksAccessAcrossTenants()
    {
        var dbName = nameof(CrossTenantIsolation_BlocksAccessAcrossTenants);
        var userA = MakeUser("same-user-id", "Admin", _tenantA);
        var fxA = CreateFixture(dbName, _tenantA, userA.UserId);
        var expA = await fxA.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Tenant A Expense",
            Amount = 999m,
            ExpenseDate = DateTime.UtcNow
        }, userA);

        var fxB = CreateFixture(dbName, _tenantB, userA.UserId);
        Assert.Empty((await fxB.Expenses.GetPagedAsync(new ExpenseQueryDto(), userA)).Items);
        Assert.Null(await fxB.Expenses.GetByIdAsync(expA.Id, userA));
        Assert.False(await fxB.Expenses.DeleteAsync(expA.Id, userA));
    }

    [Fact]
    public void Permissions_AllowAllTenantUsersOwnTracker_BlockTenantlessSystemAdmin()
    {
        var admin = MakeUser("a", "Admin", _tenantA);
        var sales = MakeUser("s", "Sales", _tenantA);
        var sysAdminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "sys"), new Claim(ClaimTypes.Role, "SystemAdmin")], "test"));

        Assert.True(admin.IsSalesOnly); // Own expenses only for every role
        Assert.Contains(ExpensePermissions.Delete, sales.Permissions);
        Assert.Contains(ExpensePermissions.ManageBudgets, sales.Permissions);
        Assert.False(ExpenseAuthorizationHelper.HasPermission(sysAdminPrincipal, ExpensePermissions.View));
    }

    [Fact]
    public async Task ArchitecturalIndependence_ExpenseOpsNeverModifySalesProductsOrInventory()
    {
        var user = MakeUser("user-1", "Admin", _tenantA);
        var fx = CreateFixture(nameof(ArchitecturalIndependence_ExpenseOpsNeverModifySalesProductsOrInventory), _tenantA, user.UserId);

        var product = new Product { TenantId = _tenantA, Name = "Water Pack", SKU = "W-01", Price = 100m, Cost = 60m, QuantityInStock = 50 };
        var sale = new Sale { TenantId = _tenantA, SaleNumber = "S-001", TotalAmount = 500m, Status = "Completed" };
        var purchase = new Purchase { TenantId = _tenantA, PurchaseNumber = "P-001", TotalAmount = 300m, Status = "Completed" };
        fx.Db.Products.Add(product);
        fx.Db.Sales.Add(sale);
        fx.Db.Purchases.Add(purchase);
        await fx.Db.SaveChangesAsync();

        var created = await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Utility", Amount = 800m, ExpenseDate = DateTime.UtcNow }, user);
        await fx.Expenses.DeleteAsync(created.Id, user);

        Assert.Equal(50, (await fx.Db.Products.FindAsync(product.Id))!.QuantityInStock);
        Assert.Equal(500m, (await fx.Db.Sales.FindAsync(sale.Id))!.TotalAmount);
        Assert.Equal(300m, (await fx.Db.Purchases.FindAsync(purchase.Id))!.TotalAmount);
    }

    [Fact]
    public async Task CustomCategoryAndMethod_RejectCollisionWithSharedDefault_AllowCrossUserSameCustomName()
    {
        var dbName = nameof(CustomCategoryAndMethod_RejectCollisionWithSharedDefault_AllowCrossUserSameCustomName);
        var userA = MakeUser("user-a", "Sales", _tenantA);
        var userB = MakeUser("user-b", "Sales", _tenantA);
        var fxA = CreateFixture(dbName, _tenantA, userA.UserId);
        var fxB = CreateFixture(dbName, _tenantA, userB.UserId);

        // Colliding with shared default "Rent" / "Cash" (case-insensitive) must be rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fxA.Categories.CreateAsync(new SaveExpenseCategoryDto { Name = "  rent  " }, userA));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fxA.Methods.CreateAsync(new SaveExpensePaymentMethodDto { Name = "CASH" }, userA));

        // Same custom name across different users remains allowed independently
        var catA = await fxA.Categories.CreateAsync(new SaveExpenseCategoryDto { Name = "Team Coffee" }, userA);
        var catB = await fxB.Categories.CreateAsync(new SaveExpenseCategoryDto { Name = "Team Coffee" }, userB);
        Assert.NotEqual(catA.Id, catB.Id);

        // Renaming custom category to collide with shared default must be rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fxA.Categories.UpdateAsync(catA.Id, new SaveExpenseCategoryDto { Name = "Food" }, userA));
    }

    [Fact]
    public async Task IdempotentCreate_ReturnsExistingRecordForExpenseRecurringAndBudget()
    {
        var user = MakeUser("user-idem", "Admin", _tenantA);
        var fx = CreateFixture(nameof(IdempotentCreate_ReturnsExistingRecordForExpenseRecurringAndBudget), _tenantA, user.UserId);

        var e1 = await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Power Bill",
            Amount = 420m,
            ExpenseDate = DateTime.UtcNow.Date,
            IdempotencyKey = "idem-exp-1"
        }, user);
        var e2 = await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Power Bill",
            Amount = 420m,
            ExpenseDate = DateTime.UtcNow.Date,
            IdempotencyKey = "idem-exp-1"
        }, user);
        Assert.Equal(e1.Id, e2.Id);
        Assert.Equal("idem-exp-1", e2.IdempotencyKey);

        var r1 = await fx.Recurring.CreateAsync(new SaveRecurringExpenseDto
        {
            Title = "Fiber",
            ExpectedAmount = 1500m,
            StartDate = DateTime.UtcNow.Date,
            IdempotencyKey = "idem-rec-1"
        }, user);
        var r2 = await fx.Recurring.CreateAsync(new SaveRecurringExpenseDto
        {
            Title = "Fiber",
            ExpectedAmount = 1500m,
            StartDate = DateTime.UtcNow.Date,
            IdempotencyKey = "idem-rec-1"
        }, user);
        Assert.Equal(r1.Id, r2.Id);
        Assert.Equal("idem-rec-1", r2.IdempotencyKey);

        var b1 = await fx.Budgets.CreateAsync(new SaveExpenseBudgetDto
        {
            Name = "Monthly Cap",
            Amount = 5000m,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddDays(30),
            IdempotencyKey = "idem-bud-1"
        }, user);
        var b2 = await fx.Budgets.CreateAsync(new SaveExpenseBudgetDto
        {
            Name = "Monthly Cap",
            Amount = 5000m,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddDays(30),
            IdempotencyKey = "idem-bud-1"
        }, user);
        Assert.Equal(b1.Id, b2.Id);
        Assert.Equal("idem-bud-1", b2.IdempotencyKey);
    }

    [Fact]
    public async Task Dashboard_ComputesStatCards_ForPaidAndUnpaid_AndRejectsInvalidEnumZero()
    {
        var user = MakeUser("user-dash", "Admin", _tenantA);
        var fx = CreateFixture(nameof(Dashboard_ComputesStatCards_ForPaidAndUnpaid_AndRejectsInvalidEnumZero), _tenantA, user.UserId);
        var cats = await fx.Categories.GetAllAsync(user);
        var methods = await fx.Methods.GetAllAsync(user);
        var today = ExpenseDateRangeHelper.StartOfDay(DateTime.UtcNow);
        var prevMonthDate = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(-2);

        // Invalid enum value 0 (previously sent by older mobile client) must be rejected
        await Assert.ThrowsAsync<ValidationException>(() => fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Bad Status",
            Amount = 100m,
            ExpenseDate = today,
            Status = (ExpenseStatus)0
        }, user));
        await Assert.ThrowsAsync<ValidationException>(() => fx.Recurring.CreateAsync(new SaveRecurringExpenseDto
        {
            Title = "Bad Freq",
            ExpectedAmount = 100m,
            StartDate = today,
            Frequency = (RecurrenceFrequency)0
        }, user));
        await Assert.ThrowsAsync<ValidationException>(() => fx.Budgets.CreateAsync(new SaveExpenseBudgetDto
        {
            Name = "Bad Period",
            Amount = 1000m,
            StartDate = today,
            EndDate = today.AddDays(10),
            PeriodType = (BudgetPeriodType)0
        }, user));

        var fuel = cats.First(c => c.Name == "Fuel");
        var cash = methods.First(m => m.Name == "Cash");

        var paidToday = await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Fuel Today",
            Amount = 500m,
            ExpenseDate = today,
            CategoryId = fuel.Id,
            PaymentMethodId = cash.Id,
            Status = ExpenseStatus.Paid
        }, user);
        await Assert.ThrowsAsync<ValidationException>(() => fx.Expenses.UpdateAsync(paidToday.Id, new UpdateExpenseDto
        {
            Title = "Fuel Today",
            Amount = 500m,
            ExpenseDate = today,
            Status = (ExpenseStatus)0
        }, user));

        await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Prior Month Paid",
            Amount = 300m,
            ExpenseDate = prevMonthDate,
            CategoryId = fuel.Id,
            PaymentMethodId = cash.Id,
            Status = ExpenseStatus.Paid
        }, user);

        await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Pending Rent",
            Amount = 1200m,
            ExpenseDate = today,
            CategoryId = cats.First(c => c.Name == "Rent").Id,
            Status = ExpenseStatus.Unpaid
        }, user);

        var dash = await fx.Expenses.GetDashboardAsync("this_month", null, null, user);

        Assert.Equal(800m, dash.TotalExpensesAllTime);
        Assert.Equal(500m, dash.ExpensesToday);
        Assert.Equal(500m, dash.ExpensesThisMonth);
        Assert.Equal(500m, dash.TotalForSelectedRange);
        Assert.Equal(1, dash.ExpenseCountForSelectedRange);
        Assert.True(dash.AverageDailyExpense > 0m);
        Assert.Equal(1, dash.UnpaidDueCount);
        Assert.Equal(1200m, dash.UnpaidDueAmount);
        Assert.Equal("Fuel", dash.HighestCategory?.CategoryName);
        Assert.Single(dash.CategoryDistribution);
        Assert.Single(dash.PaymentMethodDistribution);
    }
}
