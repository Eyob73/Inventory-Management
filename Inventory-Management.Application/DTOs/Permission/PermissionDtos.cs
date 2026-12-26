using System.Text.Json.Serialization;

namespace Inventory_Management.Application.DTOs.Permission;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PermissionOverrideState
{
    Inherit = 0,
    Grant = 1,
    Revoke = 2
}

public sealed record PermissionActorContext(
    string UserId,
    string DisplayName,
    string? Email,
    Guid? TenantId,
    bool IsSystemAdmin,
    IReadOnlyCollection<string> Roles);

public class PermissionItemDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string CategoryKey { get; set; } = string.Empty;
    public int CategoryOrder { get; set; }
    public int DisplayOrder { get; set; }
}

public class PermissionCategoryGroupDto
{
    public string Category { get; set; } = string.Empty;
    public string CategoryKey { get; set; } = string.Empty;
    public int CategoryOrder { get; set; }
    public List<PermissionItemDto> Permissions { get; set; } = [];
}

public class MyPermissionsDto
{
    public string UserId { get; set; } = string.Empty;
    public List<string> Roles { get; set; } = [];
    public bool IsSuperAdmin { get; set; }
    public List<string> Permissions { get; set; } = [];
    public long Version { get; set; }
}

public class RolePermissionItemDto
{
    public string PermissionCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string CategoryKey { get; set; } = string.Empty;
    public int CategoryOrder { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsGranted { get; set; }
    public bool IsGlobalDefault { get; set; }
    public bool IsTenantOverridden { get; set; }
    public bool IsProtected { get; set; }
}

public class RolePermissionsDto
{
    public string RoleId { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public int UserCount { get; set; }
    public bool IsImmutable { get; set; }
    public bool IsTenantScoped { get; set; }
    public List<RolePermissionItemDto> Permissions { get; set; } = [];
}

public class RolePermissionChangeDto
{
    public string PermissionCode { get; set; } = string.Empty;
    public bool IsGranted { get; set; }
}

public class UpdateRolePermissionsRequestDto
{
    public List<RolePermissionChangeDto> Changes { get; set; } = [];
    public string? Reason { get; set; }
}

public class UserPermissionEntryDto
{
    public string PermissionCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string CategoryKey { get; set; } = string.Empty;
    public int CategoryOrder { get; set; }
    public int DisplayOrder { get; set; }
    public bool InheritedFromRole { get; set; }
    public PermissionOverrideState OverrideState { get; set; }
    public bool EffectiveGranted { get; set; }
    public string? Reason { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class UserPermissionSummaryDto
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public Guid? TenantId { get; set; }
    public List<string> Roles { get; set; } = [];
    public bool IsLockedOut { get; set; }
    public bool IsActive { get; set; }
    public bool IsSuperAdmin { get; set; }
    public int EffectivePermissionCount { get; set; }
    public int GrantedOverridesCount { get; set; }
    public int RevokedOverridesCount { get; set; }
    public List<string> EffectivePermissions { get; set; } = [];
}

public class UserPermissionDetailDto : UserPermissionSummaryDto
{
    public bool CanEdit { get; set; }
    public bool CanAssignRole { get; set; }
    public string? EditDisabledReason { get; set; }
    public List<UserPermissionEntryDto> Permissions { get; set; } = [];
}

public class UserPermissionChangeDto
{
    public string PermissionCode { get; set; } = string.Empty;
    public PermissionOverrideState State { get; set; }
    public string? Reason { get; set; }
}

public class UpdateUserPermissionsRequestDto
{
    public List<UserPermissionChangeDto> Changes { get; set; } = [];
    public string? Reason { get; set; }
}

public class AssignUserRoleRequestDto
{
    public string Role { get; set; } = string.Empty;
    public string? Reason { get; set; }
}

public class PermissionUserFilterDto
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 15;
    public string? Search { get; set; }
    public string? Role { get; set; }
    public string? Permission { get; set; }
    public string? TenantId { get; set; }
}

public class PermissionAuditLogDto
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string TargetType { get; set; } = string.Empty;
    public string? TargetUserId { get; set; }
    public string? TargetUserName { get; set; }
    public string? TargetRoleId { get; set; }
    public string? TargetRoleName { get; set; }
    public string PermissionCode { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? PreviousState { get; set; }
    public string? NewState { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class PermissionAuditFilterDto
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? TargetUserId { get; set; }
    public string? TargetRoleId { get; set; }
    public string? PermissionCode { get; set; }
    public string? Search { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}

