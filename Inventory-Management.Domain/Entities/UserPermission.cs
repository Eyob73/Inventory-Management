namespace Inventory_Management.Domain.Entities;

/// <summary>
/// Explicit individual user permission override.
/// IsGranted == true grants a permission even if the user's role does not include it.
/// IsGranted == false revokes a permission even if the user's role grants it.
/// Absence of a record means the user inherits the permission from their role(s).
/// </summary>
public class UserPermission
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public AppUser? User { get; set; }
    public Guid PermissionId { get; set; }
    public Permission? Permission { get; set; }
    public bool IsGranted { get; set; }
    public string? Reason { get; set; }
    public string? GrantedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

