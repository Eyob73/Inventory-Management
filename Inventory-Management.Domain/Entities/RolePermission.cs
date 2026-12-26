using Microsoft.AspNetCore.Identity;

namespace Inventory_Management.Domain.Entities;

/// <summary>
/// Maps an ASP.NET Identity role to a permission.
/// TenantId == null represents the global system default for that role.
/// TenantId != null represents a tenant-scoped override so one organization's
/// role customization never affects other tenants.
/// </summary>
public class RolePermission
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string RoleId { get; set; } = string.Empty;
    public IdentityRole? Role { get; set; }
    public Guid PermissionId { get; set; }
    public Permission? Permission { get; set; }
    public bool IsGranted { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? UpdatedByUserId { get; set; }
}

