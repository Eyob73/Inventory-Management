using System.Security.Claims;
using System.Text;
using FluentValidation;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Services;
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

    private sealed record Fixture(
        AppDbContext Db,
        TestTenant Tenant,
        ExpenseDefaultSeederService Seeder,
        ExpenseAuditService Audit,
        ExpenseSettingsService Settings,
        ExpenseCategoryService Categories,
        ExpensePaymentMethodService Methods,
        ExpenseBudgetService Budgets,
        ExpenseService Expenses,
        RecurringExpenseService Recurring,
        ExpenseReportService Reports);

    private Fixture CreateFixture(string dbName, Guid? tenantId)
    {
        var tenant = new TestTenant(tenantId);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        var db = new AppDbContext(options, tenant);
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

        return new Fixture(db, tenant, seeder, audit, settings, categories, methods, budgets, expenses, recurring, reports);
    }

    private static ExpenseAuthorizationHelper.ExpenseUserContext MakeUser(string userId, string role)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Name, userId),
            new(ClaimTypes.Role, role)
        };
        return ExpenseAuthorizationHelper.BuildUserContext(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }

    [Fact]
    public async Task Defaults_Seeds18CategoriesAnd8PaymentMethods_Idempotently()
    {
        var fx = CreateFixture(nameof(Defaults_Seeds18CategoriesAnd8PaymentMethods_Idempotently), _tenantA);
        var cats1 = await fx.Categories.GetAllAsync();
        var cats2 = await fx.Categories.GetAllAsync();
        var methods = await fx.Methods.GetAllAsync();

        Assert.Equal(18, cats1.Count);
        Assert.Equal(18, cats2.Count);
        Assert.Equal(8, methods.Count);
        Assert.Contains(methods, m => m.Name == "Telebirr");
        Assert.Contains(methods, m => m.Name == "CBE Birr");
    }

    [Fact]
    public async Task ExpenseCrud_AuditHistory_AndValidation_WorkCorrectly()
    {
        var fx = CreateFixture(nameof(ExpenseCrud_AuditHistory_AndValidation_WorkCorrectly), _tenantA);
        var admin = MakeUser("admin-1", "Admin");
        var cats = await fx.Categories.GetAllAsync();
        var methods = await fx.Methods.GetAllAsync();

        // Validation failure: negative/zero amount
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

        var logs = await fx.Audit.GetLogsAsync("Expense", created.Id);
        Assert.Equal(3, logs.TotalCount); // Created, Updated, Deleted
    }

    [Fact]
    public async Task Category_DeletionBlockedWhenReferenced_DeactivationAllowed()
    {
        var fx = CreateFixture(nameof(Category_DeletionBlockedWhenReferenced_DeactivationAllowed), _tenantA);
        var admin = MakeUser("admin-1", "Admin");

        var custom = await fx.Categories.CreateAsync(new SaveExpenseCategoryDto
        {
            Name = "Legal Fees",
            Icon = "gavel",
            Color = "#334155"
        }, admin);

        await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Contract Review",
            Amount = 3500m,
            ExpenseDate = DateTime.UtcNow,
            CategoryId = custom.Id
        }, admin);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fx.Categories.DeleteAsync(custom.Id, admin));

        var toggled = await fx.Categories.ToggleActiveAsync(custom.Id, admin);
        Assert.NotNull(toggled);
        Assert.False(toggled!.IsActive);
    }

    [Fact]
    public async Task RecurringExpenses_PreventsDuplicates_DefaultsUnpaid_AndLifecycleWorks()
    {
        var fx = CreateFixture(nameof(RecurringExpenses_PreventsDuplicates_DefaultsUnpaid_AndLifecycleWorks), _tenantA);
        var admin = MakeUser("admin-1", "Admin");
        var start = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);

        var template = await fx.Recurring.CreateAsync(new SaveRecurringExpenseDto
        {
            Title = "Fiber Internet",
            ExpectedAmount = 2500m,
            Frequency = RecurrenceFrequency.Monthly,
            IntervalCount = 1,
            StartDate = start,
            AutoGenerate = true,
            AutoMarkPaid = false,
            CatchUpMissedPeriods = true
        }, admin);

        var firstRun = await fx.Recurring.ProcessDueForTenantAsync(_tenantA, new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc), admin);
        Assert.Equal(3, firstRun.GeneratedExpensesCount); // Oct 1, Nov 1, Dec 1
        Assert.All(firstRun.GeneratedExpenses, e => Assert.Equal(ExpenseStatus.Unpaid, e.Status));

        // Second run must generate ZERO duplicates!
        var secondRun = await fx.Recurring.ProcessDueForTenantAsync(_tenantA, new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc), admin);
        Assert.Equal(0, secondRun.GeneratedExpensesCount);

        // Pause -> Resume -> Terminate
        var paused = await fx.Recurring.PauseAsync(template.Id, admin);
        Assert.Equal(RecurringExpenseStatus.Paused, paused!.Status);
        var resumed = await fx.Recurring.ResumeAsync(template.Id, admin);
        Assert.Equal(RecurringExpenseStatus.Active, resumed!.Status);
        var terminated = await fx.Recurring.TerminateAsync(template.Id, admin);
        Assert.Equal(RecurringExpenseStatus.Terminated, terminated!.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fx.Recurring.ResumeAsync(template.Id, admin));
    }

    [Fact]
    public async Task Budgets_CalculatesThresholds_AndExcludesUnrecordedRecurringTemplates()
    {
        var fx = CreateFixture(nameof(Budgets_CalculatesThresholds_AndExcludesUnrecordedRecurringTemplates), _tenantA);
        var admin = MakeUser("admin-1", "Admin");
        var cat = (await fx.Categories.GetAllAsync()).First(c => c.Name == "Fuel");
        var monthStart = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var monthEnd = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);

        // Create a recurring template that has NOT been recorded as a paid expense
        await fx.Recurring.CreateAsync(new SaveRecurringExpenseDto
        {
            Title = "Planned Fuel Plan",
            ExpectedAmount = 50000m,
            CategoryId = cat.Id,
            StartDate = monthStart,
            AutoGenerate = false
        }, admin);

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
        }, admin);

        // Must be 0 because recurring template is NOT an actual expense!
        Assert.Equal(0m, budget.ActualSpent);
        Assert.Equal(BudgetAlertLevel.Normal, budget.AlertLevel);

        await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Fuel 1", Amount = 750m, ExpenseDate = monthStart.AddDays(1), CategoryId = cat.Id }, admin);
        Assert.Equal(BudgetAlertLevel.Warning, (await fx.Budgets.GetByIdAsync(budget.Id))!.AlertLevel);

        await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Fuel 2", Amount = 160m, ExpenseDate = monthStart.AddDays(2), CategoryId = cat.Id }, admin);
        Assert.Equal(BudgetAlertLevel.Critical, (await fx.Budgets.GetByIdAsync(budget.Id))!.AlertLevel);

        await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Fuel 3", Amount = 200m, ExpenseDate = monthStart.AddDays(3), CategoryId = cat.Id }, admin);
        var exceeded = await fx.Budgets.GetByIdAsync(budget.Id);
        Assert.Equal(BudgetAlertLevel.Exceeded, exceeded!.AlertLevel);
        Assert.True(exceeded.IsExceeded);
        Assert.Equal(-110m, exceeded.RemainingAmount);
    }

    [Fact]
    public async Task MultiTenantIsolation_BlocksCrossTenantAccess()
    {
        var dbName = nameof(MultiTenantIsolation_BlocksCrossTenantAccess);
        var fxA = CreateFixture(dbName, _tenantA);
        var adminA = MakeUser("admin-a", "Admin");

        var expA = await fxA.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Tenant A Secret Expense",
            Amount = 999m,
            ExpenseDate = DateTime.UtcNow
        }, adminA);

        var fxB = CreateFixture(dbName, _tenantB);
        var adminB = MakeUser("admin-b", "Admin");

        var listB = await fxB.Expenses.GetPagedAsync(new ExpenseQueryDto(), adminB);
        Assert.Empty(listB.Items);
        Assert.Null(await fxB.Expenses.GetByIdAsync(expA.Id, adminB));
        Assert.False(await fxB.Expenses.DeleteAsync(expA.Id, adminB));
    }

    [Fact]
    public async Task IdempotencyKey_PreventsDuplicateExpenseCreation()
    {
        var fx = CreateFixture(nameof(IdempotencyKey_PreventsDuplicateExpenseCreation), _tenantA);
        var admin = MakeUser("admin-1", "Admin");

        var first = await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Electricity Bill",
            Amount = 1200m,
            ExpenseDate = DateTime.UtcNow,
            IdempotencyKey = "client-key-001"
        }, admin);

        var retry = await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Electricity Bill",
            Amount = 1200m,
            ExpenseDate = DateTime.UtcNow,
            IdempotencyKey = "client-key-001"
        }, admin);

        Assert.Equal(first.Id, retry.Id);
        Assert.Single((await fx.Expenses.GetPagedAsync(new ExpenseQueryDto(), admin)).Items);
    }

    [Fact]
    public async Task ReceiptAttachment_UploadDownloadDelete_ValidatesSignatureAndIsolatesTenant()
    {
        var dbName = nameof(ReceiptAttachment_UploadDownloadDelete_ValidatesSignatureAndIsolatesTenant);
        var fxA = CreateFixture(dbName, _tenantA);
        var adminA = MakeUser("admin-a", "Admin");
        var exp = await fxA.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Receipt Test",
            Amount = 450m,
            ExpenseDate = DateTime.UtcNow
        }, adminA);

        // Minimal valid PDF magic bytes
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF\n");
        var formFile = new FormFile(new MemoryStream(pdfBytes), 0, pdfBytes.Length, "file", "invoice.pdf")
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/pdf"
        };

        var att = await fxA.Expenses.UploadAttachmentAsync(exp.Id, formFile, adminA);
        Assert.Equal("application/pdf", att.ContentType);

        var dl = await fxA.Expenses.DownloadAttachmentAsync(exp.Id, att.Id, adminA);
        Assert.NotNull(dl);
        await dl!.Value.Content.DisposeAsync();

        // Cross-tenant download must return null
        var fxB = CreateFixture(dbName, _tenantB);
        var adminB = MakeUser("admin-b", "Admin");
        Assert.Null(await fxB.Expenses.DownloadAttachmentAsync(exp.Id, att.Id, adminB));

        Assert.True(await fxA.Expenses.DeleteAttachmentAsync(exp.Id, att.Id, adminA));
    }

    [Fact]
    public async Task Reports_AndExports_ReturnAccurateData()
    {
        var fx = CreateFixture(nameof(Reports_AndExports_ReturnAccurateData), _tenantA);
        var admin = MakeUser("admin-1", "Admin");
        var now = DateTime.UtcNow;
        var prevMonth = now.AddMonths(-1);

        await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Prev", Amount = 500m, ExpenseDate = prevMonth }, admin);
        await fx.Expenses.CreateAsync(new CreateExpenseDto { Title = "Curr", Amount = 750m, ExpenseDate = now }, admin);

        var report = await fx.Reports.GenerateReportAsync(new ExpenseReportQueryDto
        {
            ReportType = "monthly",
            DateRange = "this_month"
        }, admin);

        Assert.Equal(750m, report.TotalAmount);
        var csv = await fx.Reports.ExportReportAsync(new ExpenseReportQueryDto { ReportType = "monthly" }, "csv", admin);
        var xlsx = await fx.Reports.ExportReportAsync(new ExpenseReportQueryDto { ReportType = "monthly" }, "xlsx", admin);
        var pdf = await fx.Reports.ExportReportAsync(new ExpenseReportQueryDto { ReportType = "monthly" }, "pdf", admin);

        Assert.NotEmpty(csv.Content);
        Assert.Contains("Curr", Encoding.UTF8.GetString(csv.Content));
        Assert.Contains("Workbook", Encoding.UTF8.GetString(xlsx.Content));
        Assert.True(pdf.Content.Length > 500);
    }

    [Fact]
    public void RolePermissions_EnforceAdminManagerSalesSeparation()
    {
        var admin = MakeUser("a", "Admin");
        var manager = MakeUser("m", "Manager");
        var sales = MakeUser("s", "Sales");

        Assert.Contains(ExpensePermissions.Delete, admin.Permissions);
        Assert.Contains(ExpensePermissions.ManageSettings, admin.Permissions);

        Assert.Contains(ExpensePermissions.Edit, manager.Permissions);
        Assert.Contains(ExpensePermissions.ManageBudgets, manager.Permissions);
        Assert.DoesNotContain(ExpensePermissions.Delete, manager.Permissions);
        Assert.DoesNotContain(ExpensePermissions.ManageSettings, manager.Permissions);

        Assert.Contains(ExpensePermissions.View, sales.Permissions);
        Assert.Contains(ExpensePermissions.Create, sales.Permissions);
        Assert.DoesNotContain(ExpensePermissions.Edit, sales.Permissions);
        Assert.DoesNotContain(ExpensePermissions.ViewReports, sales.Permissions);
        Assert.True(sales.IsSalesOnly);
    }

    [Fact]
    public async Task ArchitecturalIndependence_ExpenseOpsNeverModifySalesProductsOrInventory()
    {
        var fx = CreateFixture(nameof(ArchitecturalIndependence_ExpenseOpsNeverModifySalesProductsOrInventory), _tenantA);
        var admin = MakeUser("admin-1", "Admin");

        var product = new Product { TenantId = _tenantA, Name = "Water Pack", SKU = "W-01", Price = 100m, Cost = 60m, QuantityInStock = 50 };
        var sale = new Sale { TenantId = _tenantA, SaleNumber = "S-001", TotalAmount = 500m, Status = "Completed" };
        var purchase = new Purchase { TenantId = _tenantA, PurchaseNumber = "P-001", TotalAmount = 300m, Status = "Completed" };
        fx.Db.Products.Add(product);
        fx.Db.Sales.Add(sale);
        fx.Db.Purchases.Add(purchase);
        await fx.Db.SaveChangesAsync();

        var created = await fx.Expenses.CreateAsync(new CreateExpenseDto
        {
            Title = "Unrelated Utility Bill",
            Amount = 800m,
            ExpenseDate = DateTime.UtcNow
        }, admin);
        await fx.Expenses.UpdateAsync(created.Id, new UpdateExpenseDto
        {
            Title = "Updated Utility Bill",
            Amount = 950m,
            ExpenseDate = DateTime.UtcNow,
            Status = ExpenseStatus.Paid
        }, admin);
        await fx.Expenses.DeleteAsync(created.Id, admin);

        // Verify zero side-effects on existing modules
        var pAfter = await fx.Db.Products.FindAsync(product.Id);
        var sAfter = await fx.Db.Sales.FindAsync(sale.Id);
        var puAfter = await fx.Db.Purchases.FindAsync(purchase.Id);

        Assert.Equal(50, pAfter!.QuantityInStock);
        Assert.Equal(60m, pAfter.Cost);
        Assert.Equal(500m, sAfter!.TotalAmount);
        Assert.Equal(300m, puAfter!.TotalAmount);
        Assert.Empty(fx.Db.InventoryTransactions);
        Assert.Empty(fx.Db.StockBatches);
    }
}

