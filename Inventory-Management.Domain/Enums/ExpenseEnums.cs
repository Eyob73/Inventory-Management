using System.Text.Json.Serialization;

namespace Inventory_Management.Domain.Enums;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExpenseStatus
{
    Paid = 1,
    Unpaid = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecurrenceFrequency
{
    Daily = 1,
    Weekly = 2,
    Monthly = 3,
    Quarterly = 4,
    Yearly = 5,
    Custom = 6
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecurringExpenseStatus
{
    Active = 1,
    Paused = 2,
    Terminated = 3,
    Completed = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BudgetPeriodType
{
    Monthly = 1,
    Yearly = 2,
    Custom = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BudgetAlertLevel
{
    Normal = 0,
    Warning = 1,
    Critical = 2,
    Exceeded = 3
}

public static class ExpensePermissions
{
    public const string ClaimType = "expense_permission";

    public const string View = "expenses.view";
    public const string Create = "expenses.create";
    public const string Edit = "expenses.edit";
    public const string Delete = "expenses.delete";
    public const string ManageCategories = "expenses.categories.manage";
    public const string ManagePaymentMethods = "expenses.payment_methods.manage";
    public const string ManageRecurring = "expenses.recurring.manage";
    public const string ManageBudgets = "expenses.budgets.manage";
    public const string ViewReports = "expenses.reports.view";
    public const string ExportReports = "expenses.reports.export";
    public const string ManageSettings = "expenses.settings.manage";

    public static readonly string[] All =
    [
        View,
        Create,
        Edit,
        Delete,
        ManageCategories,
        ManagePaymentMethods,
        ManageRecurring,
        ManageBudgets,
        ViewReports,
        ExportReports,
        ManageSettings
    ];
}

public static class ExpenseAuditActions
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deleted = "Deleted";
    public const string MarkedPaid = "MarkedPaid";
    public const string Activated = "Activated";
    public const string Deactivated = "Deactivated";
    public const string Paused = "Paused";
    public const string Resumed = "Resumed";
    public const string Terminated = "Terminated";
    public const string Completed = "Completed";
    public const string Generated = "Generated";
    public const string AttachmentUploaded = "AttachmentUploaded";
    public const string AttachmentDeleted = "AttachmentDeleted";
}

