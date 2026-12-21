using System.Security.Claims;
using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Application.Common;

public static class ExpenseAuthorizationHelper
{
    public sealed record ExpenseUserContext(
        string UserId,
        string DisplayName,
        string PrimaryRole,
        bool IsAdmin,
        bool IsManagerOrAdmin,
        bool IsSalesOnly,
        HashSet<string> Permissions);

    public static bool HasPermission(ClaimsPrincipal user, string permission)
    {
        if (user.Identity?.IsAuthenticated != true) return false;

        if (user.Claims.Any(c =>
                c.Type == ExpensePermissions.ClaimType &&
                string.Equals(c.Value, permission, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (user.IsInRole("Admin") || user.IsInRole("Administrator"))
            return true;

        if (user.IsInRole("Manager"))
        {
            return permission is
                ExpensePermissions.View or
                ExpensePermissions.Create or
                ExpensePermissions.Edit or
                ExpensePermissions.ManageCategories or
                ExpensePermissions.ManagePaymentMethods or
                ExpensePermissions.ManageRecurring or
                ExpensePermissions.ManageBudgets or
                ExpensePermissions.ViewReports or
                ExpensePermissions.ExportReports;
        }

        if (user.IsInRole("Sales"))
        {
            return permission is
                ExpensePermissions.View or
                ExpensePermissions.Create;
        }

        return false;
    }

    public static ExpenseUserContext BuildUserContext(ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var first = user.FindFirstValue("FirstName") ?? string.Empty;
        var last = user.FindFirstValue("LastName") ?? string.Empty;
        var fullName = $"{first} {last}".Trim();
        var displayName = !string.IsNullOrWhiteSpace(fullName)
            ? fullName
            : user.FindFirstValue(ClaimTypes.Name) ?? user.FindFirstValue(ClaimTypes.Email) ?? "User";

        var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        var isAdmin = roles.Any(r => r.Equals("Admin", StringComparison.OrdinalIgnoreCase) || r.Equals("Administrator", StringComparison.OrdinalIgnoreCase));
        var isManager = roles.Any(r => r.Equals("Manager", StringComparison.OrdinalIgnoreCase));
        var isSales = roles.Any(r => r.Equals("Sales", StringComparison.OrdinalIgnoreCase));

        var primaryRole = isAdmin ? "Admin" : isManager ? "Manager" : isSales ? "Sales" : roles.FirstOrDefault() ?? "User";

        var effective = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var perm in ExpensePermissions.All)
        {
            if (HasPermission(user, perm)) effective.Add(perm);
        }

        return new ExpenseUserContext(
            userId,
            displayName,
            primaryRole,
            isAdmin,
            isAdmin || isManager,
            !isAdmin && !isManager && isSales,
            effective);
    }
}

