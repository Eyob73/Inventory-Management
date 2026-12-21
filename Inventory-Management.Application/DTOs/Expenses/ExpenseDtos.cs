using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Application.DTOs.Expenses;

// ─── Permissions & Settings ───────────────────────────────────────────────────
public sealed class ExpensePermissionsDto
{
    public string Role { get; set; } = string.Empty;
    public bool CanView { get; set; }
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanManageCategories { get; set; }
    public bool CanManagePaymentMethods { get; set; }
    public bool CanManageRecurring { get; set; }
    public bool CanManageBudgets { get; set; }
    public bool CanViewReports { get; set; }
    public bool CanExportReports { get; set; }
    public bool CanManageSettings { get; set; }
    public bool OwnExpensesOnly { get; set; }
    public List<string> Permissions { get; set; } = [];
}

public sealed class ExpenseSettingsDto
{
    public Guid Id { get; set; }
    public string CurrencyCode { get; set; } = "ETB";
    public decimal DefaultWarningThresholdPercent { get; set; } = 75m;
    public decimal DefaultCriticalThresholdPercent { get; set; } = 90m;
    public bool AutoGenerateRecurringEnabled { get; set; } = true;
    public bool DefaultRecurringCatchUpMissed { get; set; }
    public bool RequireCategory { get; set; }
    public bool RequirePaymentMethod { get; set; }
    public decimal? RequireReceiptAboveAmount { get; set; }
    public int MaxAttachmentSizeMb { get; set; } = 10;
    public int FiscalYearStartMonth { get; set; } = 1;
    public DateTime UpdatedAt { get; set; }
}

public sealed class UpdateExpenseSettingsDto
{
    public string CurrencyCode { get; set; } = "ETB";
    public decimal DefaultWarningThresholdPercent { get; set; } = 75m;
    public decimal DefaultCriticalThresholdPercent { get; set; } = 90m;
    public bool AutoGenerateRecurringEnabled { get; set; } = true;
    public bool DefaultRecurringCatchUpMissed { get; set; }
    public bool RequireCategory { get; set; }
    public bool RequirePaymentMethod { get; set; }
    public decimal? RequireReceiptAboveAmount { get; set; }
    public int MaxAttachmentSizeMb { get; set; } = 10;
    public int FiscalYearStartMonth { get; set; } = 1;
}

// ─── Categories ───────────────────────────────────────────────────────────────
public sealed class ExpenseCategoryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }
    public bool IsActive { get; set; }
    public bool IsSystemDefault { get; set; }
    public int SortOrder { get; set; }
    public int ExpenseCount { get; set; }
    public decimal TotalAmount { get; set; }
    public int RecurringCount { get; set; }
    public int BudgetCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SaveExpenseCategoryDto
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Icon { get; set; } = "category";
    public string? Color { get; set; } = "#41674b";
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

// ─── Payment Methods ──────────────────────────────────────────────────────────
public sealed class ExpensePaymentMethodDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Icon { get; set; }
    public bool RequiresReference { get; set; }
    public bool IsActive { get; set; }
    public bool IsSystemDefault { get; set; }
    public int SortOrder { get; set; }
    public int ExpenseCount { get; set; }
    public decimal TotalAmount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SaveExpensePaymentMethodDto
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Description { get; set; }
    public string? Icon { get; set; } = "payments";
    public bool RequiresReference { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

// ─── Attachments ──────────────────────────────────────────────────────────────
public sealed class ExpenseAttachmentDto
{
    public Guid Id { get; set; }
    public Guid ExpenseId { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string DownloadUrl { get; set; } = string.Empty;
    public string? UploadedByName { get; set; }
    public DateTime UploadedAt { get; set; }
}

// ─── Expenses ─────────────────────────────────────────────────────────────────
public sealed class ExpenseDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public string? CategoryIcon { get; set; }
    public string? CategoryColor { get; set; }
    public decimal Amount { get; set; }
    public DateTime ExpenseDate { get; set; }
    public Guid? PaymentMethodId { get; set; }
    public string? PaymentMethodName { get; set; }
    public string? PaymentMethodIcon { get; set; }
    public string? PaymentReference { get; set; }
    public string? PaidTo { get; set; }
    public string? VendorName { get; set; }
    public string? Notes { get; set; }
    public ExpenseStatus Status { get; set; }
    public DateTime? PaidAt { get; set; }
    public Guid? RecurringExpenseId { get; set; }
    public string? RecurringExpenseTitle { get; set; }
    public string? RecurringPeriodKey { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int AttachmentCount { get; set; }
    public List<ExpenseAttachmentDto> Attachments { get; set; } = [];
}

public sealed class CreateExpenseDto
{
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid? CategoryId { get; set; }
    public decimal Amount { get; set; }
    public DateTime ExpenseDate { get; set; } = DateTime.UtcNow;
    public Guid? PaymentMethodId { get; set; }
    public string? PaymentReference { get; set; }
    public string? PaidTo { get; set; }
    public string? VendorName { get; set; }
    public string? Notes { get; set; }
    public ExpenseStatus Status { get; set; } = ExpenseStatus.Paid;
    public string? IdempotencyKey { get; set; }
}

public sealed class UpdateExpenseDto
{
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid? CategoryId { get; set; }
    public decimal Amount { get; set; }
    public DateTime ExpenseDate { get; set; }
    public Guid? PaymentMethodId { get; set; }
    public string? PaymentReference { get; set; }
    public string? PaidTo { get; set; }
    public string? VendorName { get; set; }
    public string? Notes { get; set; }
    public ExpenseStatus Status { get; set; } = ExpenseStatus.Paid;
}

public sealed class MarkExpensePaidDto
{
    public DateTime? PaidAt { get; set; }
    public Guid? PaymentMethodId { get; set; }
    public string? PaymentReference { get; set; }
    public string? Notes { get; set; }
}

public sealed class ExpenseQueryDto
{
    public string? Search { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? PaymentMethodId { get; set; }
    public ExpenseStatus? Status { get; set; }
    public string? DateRange { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public decimal? MinAmount { get; set; }
    public decimal? MaxAmount { get; set; }
    public string? VendorName { get; set; }
    public Guid? RecurringExpenseId { get; set; }
    public string SortBy { get; set; } = "expenseDate";
    public bool Descending { get; set; } = true;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed class PagedExpenseResult<T>
{
    public List<T> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages => PageSize > 0 ? (int)Math.Ceiling((double)TotalCount / PageSize) : 0;
    public bool HasPrevious => Page > 1;
    public bool HasNext => Page < TotalPages;
    public decimal TotalAmount { get; set; }
}

// ─── Recurring Expenses ───────────────────────────────────────────────────────
public sealed class RecurringExpenseDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public string? CategoryIcon { get; set; }
    public string? CategoryColor { get; set; }
    public Guid? PaymentMethodId { get; set; }
    public string? PaymentMethodName { get; set; }
    public decimal ExpectedAmount { get; set; }
    public string? PaidTo { get; set; }
    public string? VendorName { get; set; }
    public string? Notes { get; set; }
    public RecurrenceFrequency Frequency { get; set; }
    public int IntervalCount { get; set; }
    public int? CustomIntervalDays { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime NextDueDate { get; set; }
    public DateTime? EndDate { get; set; }
    public DateTime? LastGeneratedDate { get; set; }
    public string? LastGeneratedPeriodKey { get; set; }
    public RecurringExpenseStatus Status { get; set; }
    public bool AutoGenerate { get; set; }
    public bool AutoMarkPaid { get; set; }
    public bool CatchUpMissedPeriods { get; set; }
    public int GeneratedExpenseCount { get; set; }
    public int MissedPeriodsCount { get; set; }
    public string? CreatedByName { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SaveRecurringExpenseDto
{
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? PaymentMethodId { get; set; }
    public decimal ExpectedAmount { get; set; }
    public string? PaidTo { get; set; }
    public string? VendorName { get; set; }
    public string? Notes { get; set; }
    public RecurrenceFrequency Frequency { get; set; } = RecurrenceFrequency.Monthly;
    public int IntervalCount { get; set; } = 1;
    public int? CustomIntervalDays { get; set; }
    public DateTime StartDate { get; set; } = DateTime.UtcNow.Date;
    public DateTime? NextDueDate { get; set; }
    public DateTime? EndDate { get; set; }
    public bool AutoGenerate { get; set; } = true;
    public bool AutoMarkPaid { get; set; }
    public bool CatchUpMissedPeriods { get; set; }
    public string? IdempotencyKey { get; set; }
}

public sealed class RecurringGenerationResultDto
{
    public int ProcessedTemplates { get; set; }
    public int GeneratedExpensesCount { get; set; }
    public int SkippedDuplicatesCount { get; set; }
    public int SkippedMissedPeriodsCount { get; set; }
    public List<ExpenseDto> GeneratedExpenses { get; set; } = [];
}

// ─── Budgets ──────────────────────────────────────────────────────────────────
public sealed class ExpenseBudgetDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public string? CategoryColor { get; set; }
    public string? CategoryIcon { get; set; }
    public BudgetPeriodType PeriodType { get; set; }
    public decimal Amount { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public decimal WarningThresholdPercent { get; set; }
    public decimal CriticalThresholdPercent { get; set; }
    public bool IsActive { get; set; }
    public string? Notes { get; set; }

    // Computed from actual PAID expense transactions (never includes recurring templates)
    public decimal ActualSpent { get; set; }
    public decimal UnpaidScheduledInPeriod { get; set; }
    public decimal RemainingAmount { get; set; }
    public decimal UtilizationPercent { get; set; }
    public BudgetAlertLevel AlertLevel { get; set; }
    public bool IsExceeded { get; set; }
    public int TransactionCount { get; set; }

    public string? CreatedByName { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SaveExpenseBudgetDto
{
    public string Name { get; set; } = string.Empty;
    public Guid? CategoryId { get; set; }
    public BudgetPeriodType PeriodType { get; set; } = BudgetPeriodType.Monthly;
    public decimal Amount { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public decimal? WarningThresholdPercent { get; set; }
    public decimal? CriticalThresholdPercent { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
}

public sealed class ExpenseBudgetSummaryDto
{
    public int TotalBudgets { get; set; }
    public int ActiveBudgets { get; set; }
    public int NormalCount { get; set; }
    public int WarningCount { get; set; }
    public int CriticalCount { get; set; }
    public int ExceededCount { get; set; }
    public decimal TotalBudgetedAmount { get; set; }
    public decimal TotalActualSpent { get; set; }
    public decimal TotalRemaining { get; set; }
    public decimal OverallUtilizationPercent { get; set; }
    public List<ExpenseBudgetDto> Alerts { get; set; } = [];
}

// ─── Dashboard ────────────────────────────────────────────────────────────────
public sealed class ExpenseDashboardDto
{
    public string CurrencyCode { get; set; } = "ETB";
    public string DateRange { get; set; } = "this_month";
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }

    public decimal TotalExpensesAllTime { get; set; }
    public decimal ExpensesToday { get; set; }
    public decimal ExpensesThisWeek { get; set; }
    public decimal ExpensesThisMonth { get; set; }
    public decimal ExpensesThisYear { get; set; }
    public decimal TotalForSelectedRange { get; set; }
    public int ExpenseCountForSelectedRange { get; set; }
    public decimal AverageDailyExpense { get; set; }

    public decimal PreviousPeriodTotal { get; set; }
    public decimal PeriodChangePercent { get; set; }

    public int UnpaidDueCount { get; set; }
    public decimal UnpaidDueAmount { get; set; }
    public int ActiveRecurringCount { get; set; }

    public ExpenseCategoryBreakdownDto? HighestCategory { get; set; }
    public List<ExpenseDto> RecentExpenses { get; set; } = [];
    public List<ExpenseTrendPointDto> MonthlyTrends { get; set; } = [];
    public List<ExpenseCategoryBreakdownDto> CategoryDistribution { get; set; } = [];
    public List<ExpensePaymentMethodBreakdownDto> PaymentMethodDistribution { get; set; } = [];
    public List<ExpenseBudgetDto> BudgetAlerts { get; set; } = [];
}

public sealed class ExpenseTrendPointDto
{
    public string Label { get; set; } = string.Empty;
    public DateTime PeriodStart { get; set; }
    public decimal Amount { get; set; }
    public int Count { get; set; }
}

public sealed class ExpenseCategoryBreakdownDto
{
    public Guid? CategoryId { get; set; }
    public string CategoryName { get; set; } = "Uncategorized";
    public string? Icon { get; set; }
    public string? Color { get; set; }
    public decimal Amount { get; set; }
    public int Count { get; set; }
    public decimal Percentage { get; set; }
}

public sealed class ExpensePaymentMethodBreakdownDto
{
    public Guid? PaymentMethodId { get; set; }
    public string PaymentMethodName { get; set; } = "Unspecified";
    public string? Icon { get; set; }
    public decimal Amount { get; set; }
    public int Count { get; set; }
    public decimal Percentage { get; set; }
}

// ─── Reports ──────────────────────────────────────────────────────────────────
public sealed class ExpenseReportQueryDto
{
    public string ReportType { get; set; } = "monthly"; // daily|weekly|monthly|yearly|category|payment_method|custom|history|budget
    public string? DateRange { get; set; } = "this_month";
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? PaymentMethodId { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public sealed class ExpenseReportDto
{
    public string ReportType { get; set; } = string.Empty;
    public string CurrencyCode { get; set; } = "ETB";
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime PreviousStartDate { get; set; }
    public DateTime PreviousEndDate { get; set; }

    public decimal TotalAmount { get; set; }
    public int TotalCount { get; set; }
    public decimal AveragePerDay { get; set; }
    public decimal AveragePerTransaction { get; set; }
    public decimal HighestTransactionAmount { get; set; }
    public decimal PreviousPeriodTotal { get; set; }
    public decimal PeriodChangeAmount { get; set; }
    public decimal PeriodChangePercent { get; set; }

    public List<ExpenseTrendPointDto> Trend { get; set; } = [];
    public List<ExpenseCategoryBreakdownDto> Categories { get; set; } = [];
    public List<ExpensePaymentMethodBreakdownDto> PaymentMethods { get; set; } = [];
    public List<ExpenseBudgetDto> Budgets { get; set; } = [];
    public List<ExpenseDto> Transactions { get; set; } = [];
    public List<ExpenseAuditLogDto> History { get; set; } = [];
    public int TotalRowCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

// ─── Audit Logs ───────────────────────────────────────────────────────────────
public sealed class ExpenseAuditLogDto
{
    public Guid Id { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string? ChangesJson { get; set; }
    public string? PerformedByName { get; set; }
    public string? PerformedByRole { get; set; }
    public DateTime TimestampUtc { get; set; }
}

