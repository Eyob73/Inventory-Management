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

    /// <summary>
    /// Every authenticated tenant user has an independent, self-owned Expense Tracker.
    /// Strict (TenantId, OwnerUserId) isolation is enforced in the backend for every operation,
    /// so Admin, Manager, Sales, and User roles can manage only their own expense records.
    /// </summary>
    public static bool HasPermission(ClaimsPrincipal user, string permission)
    {
        if (user.Identity?.IsAuthenticated != true) return false;

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return false;

        // Tenantless SystemAdmin accounts do not have a tenant-scoped Expense Tracker.
        var tenantClaim = user.FindFirstValue("TenantId");
        if (string.IsNullOrWhiteSpace(tenantClaim) && user.IsInRole("SystemAdmin"))
            return false;

        return ExpensePermissions.All.Contains(permission, StringComparer.OrdinalIgnoreCase);
    }

    public static ExpenseUserContext BuildUserContext(ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(userId))
            throw new UnauthorizedAccessException("Authenticated user identifier is required.");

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
            true, // Always own expenses only for every role
            effective);
    }

    public static string RequireOwnerUserId(ExpenseUserContext? actor)
    {
        if (actor == null || string.IsNullOrWhiteSpace(actor.UserId))
            throw new UnauthorizedAccessException("A valid authenticated user context is required.");
        return actor.UserId.Trim();
    }
}
