namespace Inventory_Management.Domain.Entities;

public class PermissionAuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string TargetType { get; set; } = string.Empty; // "User" or "Role"
    public string? TargetUserId { get; set; }
    public string? TargetUserName { get; set; }
    public string? TargetRoleId { get; set; }
    public string? TargetRoleName { get; set; }
    public Guid? PermissionId { get; set; }
    public string PermissionCode { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty; // "Grant", "Revoke", "InheritReset", "RoleGrant", "RoleRevoke", "RoleAssigned"
    public string? PreviousState { get; set; }
    public string? NewState { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

