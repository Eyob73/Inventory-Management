using Inventory_Management.Application.Common;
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
        options.AddPolicy(ViewExpenses, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.View)));
        options.AddPolicy(CreateExpenses, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.Create)));
        options.AddPolicy(EditExpenses, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.Edit)));
        options.AddPolicy(DeleteExpenses, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.Delete)));
        options.AddPolicy(ManageCategories, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.ManageCategories)));
        options.AddPolicy(ManagePaymentMethods, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.ManagePaymentMethods)));
        options.AddPolicy(ManageRecurring, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.ManageRecurring)));
        options.AddPolicy(ManageBudgets, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.ManageBudgets)));
        options.AddPolicy(ViewReports, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.ViewReports)));
        options.AddPolicy(ExportReports, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.ExportReports)));
        options.AddPolicy(ManageSettings, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => ExpenseAuthorizationHelper.HasPermission(ctx.User, ExpensePermissions.ManageSettings)));
    }
}

