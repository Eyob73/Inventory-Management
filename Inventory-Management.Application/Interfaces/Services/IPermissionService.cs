using System.Security.Claims;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Permission;

namespace Inventory_Management.Application.Interfaces.Services;

public interface IPermissionService
{
    Task<HashSet<string>> GetEffectivePermissionsAsync(string userId, CancellationToken cancellationToken = default);
    Task<bool> HasPermissionAsync(string userId, string permissionCode, CancellationToken cancellationToken = default);
    Task<bool> HasAnyPermissionAsync(string userId, IEnumerable<string> permissionCodes, CancellationToken cancellationToken = default);
    Task<MyPermissionsDto> GetMyPermissionsAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PermissionCategoryGroupDto>> GetCatalogAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RolePermissionsDto>> GetRolesAsync(Guid? tenantIdOverride, bool isSystemAdmin, CancellationToken cancellationToken = default);
    Task<RolePermissionsDto> UpdateRolePermissionsAsync(string roleId, UpdateRolePermissionsRequestDto request, PermissionActorContext actor, Guid? tenantIdOverride, CancellationToken cancellationToken = default);
    Task<PagedResponse<UserPermissionSummaryDto>> GetUsersPagedAsync(PermissionUserFilterDto filter, bool isSystemAdmin, CancellationToken cancellationToken = default);
    Task<UserPermissionDetailDto> GetUserPermissionsAsync(string userId, PermissionActorContext actor, CancellationToken cancellationToken = default);
    Task<UserPermissionDetailDto> UpdateUserPermissionsAsync(string userId, UpdateUserPermissionsRequestDto request, PermissionActorContext actor, CancellationToken cancellationToken = default);
    Task<UserPermissionDetailDto> AssignUserRoleAsync(string userId, AssignUserRoleRequestDto request, PermissionActorContext actor, CancellationToken cancellationToken = default);
    Task<PagedResponse<PermissionAuditLogDto>> GetAuditLogsAsync(PermissionAuditFilterDto filter, bool isSystemAdmin, CancellationToken cancellationToken = default);
    Task<bool> HasOtherActivePermissionManagerAsync(Guid? tenantId, string excludingUserId, CancellationToken cancellationToken = default);
    void InvalidateUserCache(string userId);
    void InvalidateTenantCache(Guid? tenantId);
}

