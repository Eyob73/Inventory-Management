namespace Inventory_Management.Application.Common;

/// <summary>
/// Centralized, deterministic SignalR group naming conventions ensuring strict
/// multi-tenant and per-user isolation across all hub connections.
/// </summary>
public static class NotificationHubGroups
{
    public static string Tenant(Guid tenantId) => $"tenant:{tenantId:D}";

    public static string User(Guid tenantId, string userId) =>
        $"tenant:{tenantId:D}:user:{userId.Trim()}";

    public static string SystemUser(string userId) =>
        $"system:user:{userId.Trim()}";

    public static string TenantRole(Guid tenantId, string role) =>
        $"tenant:{tenantId:D}:role:{role.Trim().ToLowerInvariant()}";

    public static string SystemAdminRole() => "system:role:systemadmin";
}

