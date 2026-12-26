using Inventory_Management.Domain.Enums;
using Microsoft.AspNetCore.Authorization;

namespace Inventory_Management.Api.Authorization;

public static class ExpenseAuthorizationPolicies
{
    public const string ViewExpenses = "Expense.View";
    public const string CreateExpenses = "Expense.Create";
    public const string EditExpenses = "Expense.Edit";
    public const string DeleteExpenses = "Expense.Delete";
    public const string ManageCategories = "Expense.Categories.Manage";
    public const string ManagePaymentMethods = "Expense.PaymentMethods.Manage";
    public const string ManageRecurring = "Expense.Recurring.Manage";
    public const string ManageBudgets = "Expense.Budgets.Manage";
    public const string ViewReports = "Expense.Reports.View";
    public const string ExportReports = "Expense.Reports.Export";
    public const string ManageSettings = "Expense.Settings.Manage";

    public static void Register(AuthorizationOptions options)
    {
        options.AddPolicy(ViewExpenses, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.View)));
        options.AddPolicy(CreateExpenses, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.Create)));
        options.AddPolicy(EditExpenses, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.Edit)));
        options.AddPolicy(DeleteExpenses, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.Delete)));
        options.AddPolicy(ManageCategories, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.ManageCategories)));
        options.AddPolicy(ManagePaymentMethods, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.ManagePaymentMethods)));
        options.AddPolicy(ManageRecurring, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.ManageRecurring)));
        options.AddPolicy(ManageBudgets, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.ManageBudgets)));
        options.AddPolicy(ViewReports, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.ViewReports)));
        options.AddPolicy(ExportReports, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.ExportReports)));
        options.AddPolicy(ManageSettings, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(ExpensePermissions.ManageSettings)));
    }
}
