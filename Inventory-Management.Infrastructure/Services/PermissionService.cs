using System.Collections.Concurrent;
using System.Security.Claims;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Permission;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Infrastructure.Persistence.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Inventory_Management.Infrastructure.Services;

public class PermissionService : IPermissionService
{
    private static readonly ConcurrentDictionary<string, long> ScopeVersions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, long> UserVersions = new(StringComparer.OrdinalIgnoreCase);
    private static long _globalVersion;

    private readonly AppDbContext _context;
    private readonly UserManager<AppUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly IMemoryCache _cache;
    private readonly ICurrentTenant? _currentTenant;
    private readonly IPermissionChangeNotifier? _notifier;

    public PermissionService(
        AppDbContext context,
        UserManager<AppUser> userManager,
        RoleManager<IdentityRole> roleManager,
        IMemoryCache cache,
        ICurrentTenant? currentTenant = null,
        IPermissionChangeNotifier? notifier = null)
    {
        _context = context;
        _userManager = userManager;
        _roleManager = roleManager;
        _cache = cache;
        _currentTenant = currentTenant;
        _notifier = notifier;
    }

    private static string TenantKey(Guid? tenantId) => tenantId.HasValue ? tenantId.Value.ToString("D") : "global";

    private static long GetTenantVersion(Guid? tenantId)
        => ScopeVersions.GetValueOrDefault(TenantKey(tenantId), 0);

    private static long GetUserVersion(string userId)
        => UserVersions.GetValueOrDefault(userId, 0);

    private static string BuildCacheKey(string userId, Guid? tenantId)
        => $"perm:g{Volatile.Read(ref _globalVersion)}:t{GetTenantVersion(tenantId)}:u{GetUserVersion(userId)}:{userId}";

    public void InvalidateUserCache(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        UserVersions.AddOrUpdate(userId, 1, (_, v) => v + 1);
    }

    public void InvalidateTenantCache(Guid? tenantId)
    {
        if (!tenantId.HasValue)
        {
            Interlocked.Increment(ref _globalVersion);
            return;
        }
        ScopeVersions.AddOrUpdate(TenantKey(tenantId), 1, (_, v) => v + 1);
    }

    public async Task<HashSet<string>> GetEffectivePermissionsAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var user = await _userManager.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user == null)
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var cacheKey = BuildCacheKey(user.Id, user.TenantId);
        if (_cache.TryGetValue(cacheKey, out HashSet<string>? cached) && cached != null)
        {
            // Verify lockout dynamically even on cache hit so locked accounts lose access immediately
            if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return new HashSet<string>(cached, StringComparer.OrdinalIgnoreCase);
        }

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow)
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var roles = await _userManager.GetRolesAsync(user);
        var isSystemAdmin = roles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase));

        HashSet<string> effective;
        if (isSystemAdmin)
        {
            effective = new HashSet<string>(PermissionCatalog.AllCodes, StringComparer.OrdinalIgnoreCase);
            // Preserve tenantless SystemAdmin exclusion from tenant-scoped Expense Tracker
            if (!user.TenantId.HasValue)
            {
                foreach (var expCode in Domain.Enums.ExpensePermissions.All)
                {
                    effective.Remove(expCode);
                }
            }
        }
        else
        {
            var resolved = await ComputeUserPermissionSetAsync(user, roles, cancellationToken);
            effective = resolved.Effective;
        }

        _cache.Set(cacheKey, effective, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2),
            SlidingExpiration = TimeSpan.FromSeconds(60)
        });

        return new HashSet<string>(effective, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<bool> HasPermissionAsync(string userId, string permissionCode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(permissionCode))
            return false;

        var perms = await GetEffectivePermissionsAsync(userId, cancellationToken);
        return perms.Contains(permissionCode);
    }

    public async Task<bool> HasAnyPermissionAsync(string userId, IEnumerable<string> permissionCodes, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return false;

        var perms = await GetEffectivePermissionsAsync(userId, cancellationToken);
        return permissionCodes.Any(code => perms.Contains(code));
    }

    public async Task<MyPermissionsDto> GetMyPermissionsAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim();
        if (string.IsNullOrWhiteSpace(userId))
            throw new UnauthorizedAccessException("Authenticated user identifier is required.");

        var user = await _userManager.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new KeyNotFoundException("User not found.");

        var roles = (await _userManager.GetRolesAsync(user)).ToList();
        var isSuperAdmin = roles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase));
        var effective = await GetEffectivePermissionsAsync(user.Id, cancellationToken);

        return new MyPermissionsDto
        {
            UserId = user.Id,
            Roles = roles,
            IsSuperAdmin = isSuperAdmin,
            Permissions = effective.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(),
            Version = Volatile.Read(ref _globalVersion) + GetTenantVersion(user.TenantId) + GetUserVersion(user.Id)
        };
    }

    public async Task<IReadOnlyList<PermissionCategoryGroupDto>> GetCatalogAsync(CancellationToken cancellationToken = default)
    {
        var permissions = await _context.Permissions
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.CategoryOrder)
            .ThenBy(p => p.DisplayOrder)
            .ToListAsync(cancellationToken);

        return permissions
            .GroupBy(p => new { p.Category, p.CategoryKey, p.CategoryOrder })
            .OrderBy(g => g.Key.CategoryOrder)
            .Select(g => new PermissionCategoryGroupDto
            {
                Category = g.Key.Category,
                CategoryKey = g.Key.CategoryKey,
                CategoryOrder = g.Key.CategoryOrder,
                Permissions = g.Select(p => new PermissionItemDto
                {
                    Id = p.Id,
                    Code = p.Code,
                    Name = p.Name,
                    Description = p.Description,
                    Category = p.Category,
                    CategoryKey = p.CategoryKey,
                    CategoryOrder = p.CategoryOrder,
                    DisplayOrder = p.DisplayOrder
                }).ToList()
            })
            .ToList();
    }

    public async Task<IReadOnlyList<RolePermissionsDto>> GetRolesAsync(Guid? tenantIdOverride, bool isSystemAdmin, CancellationToken cancellationToken = default)
    {
        var scopeTenantId = ResolveEffectiveScopeTenantId(tenantIdOverride, isSystemAdmin);

        var roles = await _roleManager.Roles
            .AsNoTracking()
            .Where(r => r.Name != null)
            .OrderBy(r => r.Name)
            .ToListAsync(cancellationToken);

        if (!isSystemAdmin)
        {
            roles = roles
                .Where(r => !string.Equals(r.Name, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        // Order standard roles logically
        roles = roles.OrderBy(r => GetRoleSortOrder(r.Name!)).ThenBy(r => r.Name).ToList();

        var permissions = await _context.Permissions
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.CategoryOrder)
            .ThenBy(p => p.DisplayOrder)
            .ToListAsync(cancellationToken);

        var roleIds = roles.Select(r => r.Id).ToList();

        var rolePermRows = await _context.RolePermissions
            .AsNoTracking()
            .Where(rp => roleIds.Contains(rp.RoleId) && (rp.TenantId == null || (scopeTenantId.HasValue && rp.TenantId == scopeTenantId.Value)))
            .ToListAsync(cancellationToken);

        var globalMap = rolePermRows
            .Where(rp => rp.TenantId == null)
            .ToDictionary(rp => $"{rp.RoleId}:{rp.PermissionId:D}", rp => rp.IsGranted, StringComparer.OrdinalIgnoreCase);

        var tenantMap = rolePermRows
            .Where(rp => scopeTenantId.HasValue && rp.TenantId == scopeTenantId.Value)
            .ToDictionary(rp => $"{rp.RoleId}:{rp.PermissionId:D}", rp => rp.IsGranted, StringComparer.OrdinalIgnoreCase);

        // Count users per role in the active scope
        var userCounts = await CountUsersPerRoleAsync(scopeTenantId, cancellationToken);

        var result = new List<RolePermissionsDto>();
        foreach (var role in roles)
        {
            var isRoleSystemAdmin = string.Equals(role.Name, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase);
            var isRoleAdmin = string.Equals(role.Name, AppRoles.Admin, StringComparison.OrdinalIgnoreCase);

            var items = permissions.Select(p =>
            {
                var key = $"{role.Id}:{p.Id:D}";
                var globalGranted = isRoleSystemAdmin || globalMap.GetValueOrDefault(key, false);
                var hasTenantOverride = !isRoleSystemAdmin && tenantMap.ContainsKey(key);
                var effectiveGranted = isRoleSystemAdmin || (hasTenantOverride ? tenantMap[key] : globalGranted);

                return new RolePermissionItemDto
                {
                    PermissionCode = p.Code,
                    Name = p.Name,
                    Description = p.Description,
                    Category = p.Category,
                    CategoryKey = p.CategoryKey,
                    CategoryOrder = p.CategoryOrder,
                    DisplayOrder = p.DisplayOrder,
                    IsGranted = effectiveGranted,
                    IsGlobalDefault = globalGranted,
                    IsTenantOverridden = hasTenantOverride,
                    IsProtected = isRoleSystemAdmin || (isRoleAdmin && PermissionCatalog.ProtectedAdminPermissions.Contains(p.Code))
                };
            }).ToList();

            result.Add(new RolePermissionsDto
            {
                RoleId = role.Id,
                RoleName = role.Name!,
                UserCount = userCounts.GetValueOrDefault(role.Id, 0),
                IsImmutable = isRoleSystemAdmin,
                IsTenantScoped = scopeTenantId.HasValue,
                Permissions = items
            });
        }

        return result;
    }

    public async Task<RolePermissionsDto> UpdateRolePermissionsAsync(
        string roleId,
        UpdateRolePermissionsRequestDto request,
        PermissionActorContext actor,
        Guid? tenantIdOverride,
        CancellationToken cancellationToken = default)
    {
        var role = await _roleManager.FindByIdAsync(roleId)
            ?? throw new KeyNotFoundException("Role not found.");

        if (string.Equals(role.Name, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("SystemAdmin permissions cannot be modified.");

        var scopeTenantId = ResolveEffectiveScopeTenantId(tenantIdOverride, actor.IsSystemAdmin);
        if (!actor.IsSystemAdmin && !scopeTenantId.HasValue)
            throw new UnauthorizedAccessException("Tenant context is required to modify role permissions.");

        if (request.Changes == null || request.Changes.Count == 0)
        {
            var currentRoles = await GetRolesAsync(scopeTenantId, actor.IsSystemAdmin, cancellationToken);
            return currentRoles.First(r => r.RoleId == roleId);
        }

        var permissionsByCode = await _context.Permissions
            .Where(p => p.IsActive)
            .ToDictionaryAsync(p => p.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);

        foreach (var change in request.Changes)
        {
            if (!permissionsByCode.ContainsKey(change.PermissionCode))
                throw new ArgumentException($"Unknown permission code '{change.PermissionCode}'.");

            if (string.Equals(role.Name, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
                && !change.IsGranted
                && PermissionCatalog.ProtectedAdminPermissions.Contains(change.PermissionCode))
            {
                throw new InvalidOperationException(
                    $"Cannot revoke protected administrative permission '{change.PermissionCode}' from the Admin role.");
            }
        }

        var isAdminRole = string.Equals(role.Name, AppRoles.Admin, StringComparison.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;

        await ExecuteAtomicallyAsync(async () =>
        {
            var existingRows = await _context.RolePermissions
                .Where(rp => rp.RoleId == role.Id && rp.TenantId == scopeTenantId)
                .ToListAsync(cancellationToken);

            var globalRows = scopeTenantId.HasValue
                ? await _context.RolePermissions
                    .AsNoTracking()
                    .Where(rp => rp.RoleId == role.Id && rp.TenantId == null)
                    .ToListAsync(cancellationToken)
                : existingRows;

            var existingByPermId = existingRows.ToDictionary(rp => rp.PermissionId);
            var globalByPermId = globalRows.ToDictionary(rp => rp.PermissionId, rp => rp.IsGranted);

            var auditLogs = new List<PermissionAuditLog>();

            foreach (var change in request.Changes)
            {
                var perm = permissionsByCode[change.PermissionCode];
                var globalGranted = globalByPermId.GetValueOrDefault(perm.Id, false);
                existingByPermId.TryGetValue(perm.Id, out var existing);

                var previousEffective = existing != null ? existing.IsGranted : globalGranted;
                if (previousEffective == change.IsGranted)
                    continue;

                if (scopeTenantId.HasValue)
                {
                    if (existing != null)
                    {
                        if (change.IsGranted == globalGranted)
                        {
                            _context.RolePermissions.Remove(existing);
                        }
                        else
                        {
                            existing.IsGranted = change.IsGranted;
                            existing.UpdatedAt = now;
                            existing.UpdatedByUserId = actor.UserId;
                        }
                    }
                    else
                    {
                        await _context.RolePermissions.AddAsync(new RolePermission
                        {
                            Id = Guid.NewGuid(),
                            TenantId = scopeTenantId,
                            RoleId = role.Id,
                            PermissionId = perm.Id,
                            IsGranted = change.IsGranted,
                            CreatedAt = now,
                            UpdatedAt = now,
                            UpdatedByUserId = actor.UserId
                        }, cancellationToken);
                    }
                }
                else
                {
                    // SystemAdmin updating global template
                    if (existing != null)
                    {
                        existing.IsGranted = change.IsGranted;
                        existing.UpdatedAt = now;
                        existing.UpdatedByUserId = actor.UserId;
                    }
                    else
                    {
                        await _context.RolePermissions.AddAsync(new RolePermission
                        {
                            Id = Guid.NewGuid(),
                            TenantId = null,
                            RoleId = role.Id,
                            PermissionId = perm.Id,
                            IsGranted = change.IsGranted,
                            CreatedAt = now,
                            UpdatedAt = now,
                            UpdatedByUserId = actor.UserId
                        }, cancellationToken);
                    }
                }

                auditLogs.Add(new PermissionAuditLog
                {
                    Id = Guid.NewGuid(),
                    TenantId = scopeTenantId,
                    ActorUserId = actor.UserId,
                    ActorName = actor.DisplayName,
                    ActorEmail = actor.Email,
                    TargetType = "Role",
                    TargetRoleId = role.Id,
                    TargetRoleName = role.Name,
                    PermissionId = perm.Id,
                    PermissionCode = perm.Code,
                    Action = change.IsGranted ? "RoleGrant" : "RoleRevoke",
                    PreviousState = previousEffective ? "Allow" : "Deny",
                    NewState = change.IsGranted ? "Allow" : "Deny",
                    Reason = request.Reason?.Trim(),
                    CreatedAt = now
                });
            }

            if (auditLogs.Count > 0)
            {
                await _context.PermissionAuditLogs.AddRangeAsync(auditLogs, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);

                // Safety check: ensure tenant still has at least one active permission manager
                if (scopeTenantId.HasValue && isAdminRole)
                {
                    InvalidateTenantCache(scopeTenantId);
                    var stillHasManager = await HasActivePermissionManagerAsync(scopeTenantId, null, cancellationToken);
                    if (!stillHasManager)
                    {
                        throw new InvalidOperationException(
                            "This change would leave the organization without an active administrator who can manage permissions.");
                    }
                }
            }
        }, cancellationToken);

        InvalidateTenantCache(scopeTenantId);

        if (_notifier != null)
        {
            await _notifier.NotifyRolePermissionsUpdatedAsync(scopeTenantId, role.Name!, cancellationToken);
        }

        var updatedRoles = await GetRolesAsync(scopeTenantId, actor.IsSystemAdmin, cancellationToken);
        return updatedRoles.First(r => r.RoleId == role.Id);
    }

    public async Task<PagedResponse<UserPermissionSummaryDto>> GetUsersPagedAsync(
        PermissionUserFilterDto filter,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        var page = filter.Page < 1 ? 1 : filter.Page;
        var pageSize = filter.PageSize < 1 ? 15 : filter.PageSize > 100 ? 100 : filter.PageSize;

        Guid? filterTenantId = _currentTenant?.TenantId;
        if (!filterTenantId.HasValue && isSystemAdmin && !string.IsNullOrWhiteSpace(filter.TenantId))
        {
            if (string.Equals(filter.TenantId, "system", StringComparison.OrdinalIgnoreCase))
                filterTenantId = Guid.Empty;
            else if (Guid.TryParse(filter.TenantId, out var parsedTid))
                filterTenantId = parsedTid;
        }

        var query = _userManager.Users.AsNoTracking();
        if (filterTenantId.HasValue)
        {
            if (filterTenantId.Value == Guid.Empty)
                query = query.Where(u => u.TenantId == null);
            else
                query = query.Where(u => u.TenantId == filterTenantId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToLower();
            query = query.Where(u =>
                (u.FirstName != null && u.FirstName.ToLower().Contains(term)) ||
                (u.LastName != null && u.LastName.ToLower().Contains(term)) ||
                ((u.FirstName + " " + u.LastName).ToLower().Contains(term)) ||
                (u.Email != null && u.Email.ToLower().Contains(term)) ||
                (u.UserName != null && u.UserName.ToLower().Contains(term)));
        }

        var users = await query
            .OrderBy(u => u.FirstName)
            .ThenBy(u => u.LastName)
            .ThenBy(u => u.Email)
            .ToListAsync(cancellationToken);

        var needsRoleFilter = !string.IsNullOrWhiteSpace(filter.Role);
        var needsPermFilter = !string.IsNullOrWhiteSpace(filter.Permission);
        var normalizedRoleFilter = filter.Role?.Trim();
        var normalizedPermFilter = filter.Permission?.Trim();

        var summaries = new List<UserPermissionSummaryDto>();
        foreach (var user in users)
        {
            var roles = (await _userManager.GetRolesAsync(user)).ToList();
            var isUserSysAdmin = roles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase));

            if (!isSystemAdmin && isUserSysAdmin)
                continue;

            if (needsRoleFilter && !roles.Any(r => string.Equals(r, normalizedRoleFilter, StringComparison.OrdinalIgnoreCase)))
                continue;

            var resolved = await ComputeUserPermissionSetAsync(user, roles, cancellationToken);
            if (needsPermFilter && !resolved.Effective.Contains(normalizedPermFilter!))
                continue;

            var isLockedOut = user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;

            summaries.Add(new UserPermissionSummaryDto
            {
                Id = user.Id,
                Email = user.Email ?? string.Empty,
                UserName = user.UserName ?? string.Empty,
                FirstName = user.FirstName,
                LastName = user.LastName,
                FullName = BuildFullName(user),
                TenantId = user.TenantId,
                Roles = roles,
                IsLockedOut = isLockedOut,
                IsActive = !isLockedOut,
                IsSuperAdmin = isUserSysAdmin,
                EffectivePermissionCount = resolved.Effective.Count,
                GrantedOverridesCount = resolved.GrantedOverrideCount,
                RevokedOverridesCount = resolved.RevokedOverrideCount,
                EffectivePermissions = resolved.Effective.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList()
            });
        }

        var totalCount = summaries.Count;
        var pagedItems = summaries
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new PagedResponse<UserPermissionSummaryDto>
        {
            Items = pagedItems,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<UserPermissionDetailDto> GetUserPermissionsAsync(
        string userId,
        PermissionActorContext actor,
        CancellationToken cancellationToken = default)
    {
        var user = await FindAccessibleUserAsync(userId, actor, cancellationToken);
        var roles = (await _userManager.GetRolesAsync(user)).ToList();
        var isTargetSuperAdmin = roles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase));

        var permissions = await _context.Permissions
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.CategoryOrder)
            .ThenBy(p => p.DisplayOrder)
            .ToListAsync(cancellationToken);

        var resolved = await ComputeUserPermissionSetAsync(user, roles, cancellationToken);
        var userOverrides = await _context.UserPermissions
            .AsNoTracking()
            .Where(up => up.UserId == user.Id)
            .ToDictionaryAsync(up => up.PermissionId, cancellationToken);

        var isLockedOut = user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;

        bool canEdit = true;
        bool canAssignRole = actor.IsSystemAdmin || actor.Roles.Contains(AppRoles.Admin, StringComparer.OrdinalIgnoreCase)
            || (await HasPermissionAsync(actor.UserId, Permissions.Users.AssignRoles, cancellationToken));
        string? disabledReason = null;

        if (isTargetSuperAdmin)
        {
            canEdit = false;
            canAssignRole = false;
            disabledReason = "Super Admin accounts retain full system access and cannot be restricted.";
        }
        else if (string.Equals(user.Id, actor.UserId, StringComparison.Ordinal))
        {
            canEdit = false;
            canAssignRole = false;
            disabledReason = "You cannot modify your own permissions or role.";
        }

        var entries = permissions.Select(p =>
        {
            var inherited = isTargetSuperAdmin
                ? (user.TenantId.HasValue || !Domain.Enums.ExpensePermissions.All.Contains(p.Code, StringComparer.OrdinalIgnoreCase))
                : resolved.Inherited.Contains(p.Code);

            var overrideState = PermissionOverrideState.Inherit;
            string? reason = null;
            DateTime? updatedAt = null;
            if (!isTargetSuperAdmin && userOverrides.TryGetValue(p.Id, out var ov))
            {
                overrideState = ov.IsGranted ? PermissionOverrideState.Grant : PermissionOverrideState.Revoke;
                reason = ov.Reason;
                updatedAt = ov.UpdatedAt;
            }

            var effective = overrideState switch
            {
                PermissionOverrideState.Grant => true,
                PermissionOverrideState.Revoke => false,
                _ => inherited
            };

            return new UserPermissionEntryDto
            {
                PermissionCode = p.Code,
                Name = p.Name,
                Description = p.Description,
                Category = p.Category,
                CategoryKey = p.CategoryKey,
                CategoryOrder = p.CategoryOrder,
                DisplayOrder = p.DisplayOrder,
                InheritedFromRole = inherited,
                OverrideState = overrideState,
                EffectiveGranted = effective,
                Reason = reason,
                UpdatedAt = updatedAt
            };
        }).ToList();

        return new UserPermissionDetailDto
        {
            Id = user.Id,
            Email = user.Email ?? string.Empty,
            UserName = user.UserName ?? string.Empty,
            FirstName = user.FirstName,
            LastName = user.LastName,
            FullName = BuildFullName(user),
            TenantId = user.TenantId,
            Roles = roles,
            IsLockedOut = isLockedOut,
            IsActive = !isLockedOut,
            IsSuperAdmin = isTargetSuperAdmin,
            EffectivePermissionCount = entries.Count(e => e.EffectiveGranted),
            GrantedOverridesCount = entries.Count(e => e.OverrideState == PermissionOverrideState.Grant),
            RevokedOverridesCount = entries.Count(e => e.OverrideState == PermissionOverrideState.Revoke),
            EffectivePermissions = entries.Where(e => e.EffectiveGranted).Select(e => e.PermissionCode).ToList(),
            CanEdit = canEdit,
            CanAssignRole = canAssignRole,
            EditDisabledReason = disabledReason,
            Permissions = entries
        };
    }

    public async Task<UserPermissionDetailDto> UpdateUserPermissionsAsync(
        string userId,
        UpdateUserPermissionsRequestDto request,
        PermissionActorContext actor,
        CancellationToken cancellationToken = default)
    {
        var user = await FindAccessibleUserAsync(userId, actor, cancellationToken);

        // Enforce self-modification guard
        if (string.Equals(user.Id, actor.UserId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("You cannot modify your own permissions.");

        var roles = (await _userManager.GetRolesAsync(user)).ToList();
        if (roles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase)))
            throw new UnauthorizedAccessException("Super Admin permissions cannot be modified.");

        if (request.Changes == null || request.Changes.Count == 0)
            return await GetUserPermissionsAsync(user.Id, actor, cancellationToken);

        var permissionsByCode = await _context.Permissions
            .Where(p => p.IsActive)
            .ToDictionaryAsync(p => p.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);

        foreach (var change in request.Changes)
        {
            if (!permissionsByCode.ContainsKey(change.PermissionCode))
                throw new ArgumentException($"Unknown permission code '{change.PermissionCode}'.");
        }

        var resolvedBefore = await ComputeUserPermissionSetAsync(user, roles, cancellationToken);
        var now = DateTime.UtcNow;

        await ExecuteAtomicallyAsync(async () =>
        {
            var existingOverrides = await _context.UserPermissions
                .Where(up => up.UserId == user.Id)
                .ToListAsync(cancellationToken);

            var existingByPermId = existingOverrides.ToDictionary(up => up.PermissionId);
            var auditLogs = new List<PermissionAuditLog>();

            foreach (var change in request.Changes)
            {
                var perm = permissionsByCode[change.PermissionCode];
                var inheritedAllow = resolvedBefore.Inherited.Contains(perm.Code);
                existingByPermId.TryGetValue(perm.Id, out var existing);

                var prevState = existing != null
                    ? (existing.IsGranted ? "ExplicitGrant" : "ExplicitRevoke")
                    : (inheritedAllow ? "InheritedAllow" : "InheritedDeny");

                var targetReason = string.IsNullOrWhiteSpace(change.Reason)
                    ? request.Reason?.Trim()
                    : change.Reason.Trim();

                if (change.State == PermissionOverrideState.Inherit)
                {
                    if (existing == null) continue;
                    _context.UserPermissions.Remove(existing);

                    auditLogs.Add(new PermissionAuditLog
                    {
                        Id = Guid.NewGuid(),
                        TenantId = user.TenantId,
                        ActorUserId = actor.UserId,
                        ActorName = actor.DisplayName,
                        ActorEmail = actor.Email,
                        TargetType = "User",
                        TargetUserId = user.Id,
                        TargetUserName = BuildFullName(user),
                        PermissionId = perm.Id,
                        PermissionCode = perm.Code,
                        Action = "InheritReset",
                        PreviousState = prevState,
                        NewState = inheritedAllow ? "InheritedAllow" : "InheritedDeny",
                        Reason = targetReason,
                        CreatedAt = now
                    });
                }
                else
                {
                    var isGrant = change.State == PermissionOverrideState.Grant;
                    var newStateLabel = isGrant ? "ExplicitGrant" : "ExplicitRevoke";

                    if (existing != null && existing.IsGranted == isGrant)
                        continue;

                    if (existing != null)
                    {
                        existing.IsGranted = isGrant;
                        existing.Reason = targetReason;
                        existing.GrantedByUserId = actor.UserId;
                        existing.UpdatedAt = now;
                    }
                    else
                    {
                        await _context.UserPermissions.AddAsync(new UserPermission
                        {
                            Id = Guid.NewGuid(),
                            TenantId = user.TenantId,
                            UserId = user.Id,
                            PermissionId = perm.Id,
                            IsGranted = isGrant,
                            Reason = targetReason,
                            GrantedByUserId = actor.UserId,
                            CreatedAt = now,
                            UpdatedAt = now
                        }, cancellationToken);
                    }

                    auditLogs.Add(new PermissionAuditLog
                    {
                        Id = Guid.NewGuid(),
                        TenantId = user.TenantId,
                        ActorUserId = actor.UserId,
                        ActorName = actor.DisplayName,
                        ActorEmail = actor.Email,
                        TargetType = "User",
                        TargetUserId = user.Id,
                        TargetUserName = BuildFullName(user),
                        PermissionId = perm.Id,
                        PermissionCode = perm.Code,
                        Action = isGrant ? "Grant" : "Revoke",
                        PreviousState = prevState,
                        NewState = newStateLabel,
                        Reason = targetReason,
                        CreatedAt = now
                    });
                }
            }

            if (auditLogs.Count > 0)
            {
                await _context.PermissionAuditLogs.AddRangeAsync(auditLogs, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);

                // Safety check: prevent removing the last active permission manager in the tenant
                InvalidateUserCache(user.Id);
                if (user.TenantId.HasValue && resolvedBefore.Effective.Contains(Permissions.Users.ManagePermissions))
                {
                    var stillHasManager = await HasActivePermissionManagerAsync(user.TenantId, null, cancellationToken);
                    if (!stillHasManager)
                    {
                        throw new InvalidOperationException(
                            "Cannot remove permission management access from the last active administrator in the organization.");
                    }
                }
            }
        }, cancellationToken);

        InvalidateUserCache(user.Id);

        if (_notifier != null)
        {
            await _notifier.NotifyUserPermissionsUpdatedAsync(user.TenantId, user.Id, cancellationToken);
        }

        return await GetUserPermissionsAsync(user.Id, actor, cancellationToken);
    }

    public async Task<UserPermissionDetailDto> AssignUserRoleAsync(
        string userId,
        AssignUserRoleRequestDto request,
        PermissionActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Role))
            throw new ArgumentException("Role name is required.");

        var requestedRole = request.Role.Trim();
        var user = await FindAccessibleUserAsync(userId, actor, cancellationToken);

        if (string.Equals(user.Id, actor.UserId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("You cannot modify your own role.");

        if (!actor.IsSystemAdmin && string.Equals(requestedRole, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Tenant administrators cannot assign the SystemAdmin role.");

        var currentRoles = (await _userManager.GetRolesAsync(user)).ToList();
        if (currentRoles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase)) && !actor.IsSystemAdmin)
            throw new UnauthorizedAccessException("Tenant administrators cannot modify a SystemAdmin account.");

        var roleExists = await _roleManager.RoleExistsAsync(requestedRole);
        if (!roleExists)
            throw new ArgumentException($"Role '{requestedRole}' does not exist.");

        var canonicalRole = (await _roleManager.FindByNameAsync(requestedRole))?.Name ?? requestedRole;

        // Last-admin check before demoting from Admin
        if (user.TenantId.HasValue
            && currentRoles.Any(r => string.Equals(r, AppRoles.Admin, StringComparison.OrdinalIgnoreCase))
            && !string.Equals(canonicalRole, AppRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            var hasOther = await HasOtherActivePermissionManagerAsync(user.TenantId, user.Id, cancellationToken);
            if (!hasOther)
            {
                throw new InvalidOperationException(
                    "Cannot change the role of the last active administrator who can manage permissions.");
            }
        }

        await ExecuteAtomicallyAsync(async () =>
        {
            if (currentRoles.Count > 0)
            {
                var removeResult = await _userManager.RemoveFromRolesAsync(user, currentRoles);
                if (!removeResult.Succeeded)
                    throw new InvalidOperationException(string.Join(" ", removeResult.Errors.Select(e => e.Description)));
            }

            var addResult = await _userManager.AddToRoleAsync(user, canonicalRole);
            if (!addResult.Succeeded)
                throw new InvalidOperationException(string.Join(" ", addResult.Errors.Select(e => e.Description)));

            await _context.PermissionAuditLogs.AddAsync(new PermissionAuditLog
            {
                Id = Guid.NewGuid(),
                TenantId = user.TenantId,
                ActorUserId = actor.UserId,
                ActorName = actor.DisplayName,
                ActorEmail = actor.Email,
                TargetType = "User",
                TargetUserId = user.Id,
                TargetUserName = BuildFullName(user),
                TargetRoleName = canonicalRole,
                PermissionCode = "*",
                Action = "RoleAssigned",
                PreviousState = string.Join(", ", currentRoles),
                NewState = canonicalRole,
                Reason = request.Reason?.Trim(),
                CreatedAt = DateTime.UtcNow
            }, cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        InvalidateUserCache(user.Id);

        if (_notifier != null)
        {
            await _notifier.NotifyUserPermissionsUpdatedAsync(user.TenantId, user.Id, cancellationToken);
        }

        return await GetUserPermissionsAsync(user.Id, actor, cancellationToken);
    }

    public async Task<PagedResponse<PermissionAuditLogDto>> GetAuditLogsAsync(
        PermissionAuditFilterDto filter,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        var page = filter.Page < 1 ? 1 : filter.Page;
        var pageSize = filter.PageSize < 1 ? 20 : filter.PageSize > 100 ? 100 : filter.PageSize;

        var query = _context.PermissionAuditLogs.AsNoTracking();

        if (!isSystemAdmin && _currentTenant?.TenantId != null)
        {
            query = query.Where(l => l.TenantId == _currentTenant.TenantId);
        }
        else if (_currentTenant?.TenantId != null)
        {
            query = query.Where(l => l.TenantId == _currentTenant.TenantId);
        }

        if (!string.IsNullOrWhiteSpace(filter.TargetUserId))
            query = query.Where(l => l.TargetUserId == filter.TargetUserId);

        if (!string.IsNullOrWhiteSpace(filter.TargetRoleId))
            query = query.Where(l => l.TargetRoleId == filter.TargetRoleId);

        if (!string.IsNullOrWhiteSpace(filter.PermissionCode))
            query = query.Where(l => l.PermissionCode == filter.PermissionCode);

        if (filter.StartDate.HasValue)
            query = query.Where(l => l.CreatedAt >= DateTime.SpecifyKind(filter.StartDate.Value, DateTimeKind.Utc));

        if (filter.EndDate.HasValue)
            query = query.Where(l => l.CreatedAt <= DateTime.SpecifyKind(filter.EndDate.Value.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc));

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToLower();
            query = query.Where(l =>
                l.ActorName.ToLower().Contains(term) ||
                (l.ActorEmail != null && l.ActorEmail.ToLower().Contains(term)) ||
                (l.TargetUserName != null && l.TargetUserName.ToLower().Contains(term)) ||
                (l.TargetRoleName != null && l.TargetRoleName.ToLower().Contains(term)) ||
                l.PermissionCode.ToLower().Contains(term) ||
                l.Action.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(l => l.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new PermissionAuditLogDto
            {
                Id = l.Id,
                TenantId = l.TenantId,
                ActorUserId = l.ActorUserId,
                ActorName = l.ActorName,
                ActorEmail = l.ActorEmail,
                TargetType = l.TargetType,
                TargetUserId = l.TargetUserId,
                TargetUserName = l.TargetUserName,
                TargetRoleId = l.TargetRoleId,
                TargetRoleName = l.TargetRoleName,
                PermissionCode = l.PermissionCode,
                Action = l.Action,
                PreviousState = l.PreviousState,
                NewState = l.NewState,
                Reason = l.Reason,
                CreatedAt = l.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResponse<PermissionAuditLogDto>
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public Task<bool> HasOtherActivePermissionManagerAsync(Guid? tenantId, string excludingUserId, CancellationToken cancellationToken = default)
        => HasActivePermissionManagerAsync(tenantId, excludingUserId, cancellationToken);

    private async Task<bool> HasActivePermissionManagerAsync(Guid? tenantId, string? excludingUserId, CancellationToken cancellationToken)
    {
        if (!tenantId.HasValue)
            return true;

        var now = DateTimeOffset.UtcNow;
        var activeUsers = await _userManager.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId.Value
                        && (excludingUserId == null || u.Id != excludingUserId)
                        && (!u.LockoutEnabled || !u.LockoutEnd.HasValue || u.LockoutEnd.Value <= now))
            .ToListAsync(cancellationToken);

        foreach (var u in activeUsers)
        {
            var roles = await _userManager.GetRolesAsync(u);
            var resolved = await ComputeUserPermissionSetAsync(u, roles, cancellationToken);
            if (resolved.Effective.Contains(Permissions.Users.ManagePermissions))
                return true;
        }

        return false;
    }

    private sealed record ResolvedPermissions(
        HashSet<string> Inherited,
        HashSet<string> Effective,
        int GrantedOverrideCount,
        int RevokedOverrideCount);

    private async Task<ResolvedPermissions> ComputeUserPermissionSetAsync(
        AppUser user,
        IList<string> roles,
        CancellationToken cancellationToken)
    {
        var allPermissions = await _context.Permissions
            .AsNoTracking()
            .Where(p => p.IsActive)
            .ToListAsync(cancellationToken);

        var permsById = allPermissions.ToDictionary(p => p.Id, p => p.Code);

        var isSuperAdmin = roles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase));
        if (isSuperAdmin)
        {
            var allCodes = allPermissions.Select(p => p.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!user.TenantId.HasValue)
            {
                foreach (var expCode in Domain.Enums.ExpensePermissions.All)
                    allCodes.Remove(expCode);
            }
            return new ResolvedPermissions(
                new HashSet<string>(allCodes, StringComparer.OrdinalIgnoreCase),
                allCodes,
                0,
                0);
        }

        // Resolve role IDs
        var normalizedRoleNames = roles
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.ToUpperInvariant())
            .ToList();

        var roleIds = await _roleManager.Roles
            .AsNoTracking()
            .Where(r => r.NormalizedName != null && normalizedRoleNames.Contains(r.NormalizedName))
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);

        var inherited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (roleIds.Count > 0)
        {
            var rpRows = await _context.RolePermissions
                .AsNoTracking()
                .Where(rp => roleIds.Contains(rp.RoleId)
                             && (rp.TenantId == null || (user.TenantId.HasValue && rp.TenantId == user.TenantId.Value)))
                .ToListAsync(cancellationToken);

            var byRole = rpRows.GroupBy(rp => rp.RoleId);
            foreach (var roleGroup in byRole)
            {
                var globalForRole = roleGroup
                    .Where(rp => rp.TenantId == null)
                    .ToDictionary(rp => rp.PermissionId, rp => rp.IsGranted);

                var tenantForRole = roleGroup
                    .Where(rp => user.TenantId.HasValue && rp.TenantId == user.TenantId.Value)
                    .ToDictionary(rp => rp.PermissionId, rp => rp.IsGranted);

                foreach (var perm in allPermissions)
                {
                    var isGranted = tenantForRole.TryGetValue(perm.Id, out var tVal)
                        ? tVal
                        : globalForRole.GetValueOrDefault(perm.Id, false);

                    if (isGranted)
                        inherited.Add(perm.Code);
                }
            }
        }

        var effective = new HashSet<string>(inherited, StringComparer.OrdinalIgnoreCase);
        var overrides = await _context.UserPermissions
            .AsNoTracking()
            .Where(up => up.UserId == user.Id)
            .ToListAsync(cancellationToken);

        var grantedOverrides = 0;
        var revokedOverrides = 0;
        foreach (var ov in overrides)
        {
            if (!permsById.TryGetValue(ov.PermissionId, out var code))
                continue;

            if (ov.IsGranted)
            {
                effective.Add(code);
                grantedOverrides++;
            }
            else
            {
                effective.Remove(code);
                revokedOverrides++;
            }
        }

        return new ResolvedPermissions(inherited, effective, grantedOverrides, revokedOverrides);
    }

    private async Task<AppUser> FindAccessibleUserAsync(string userId, PermissionActorContext actor, CancellationToken cancellationToken)
    {
        var user = await _userManager.Users
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new KeyNotFoundException("User not found.");

        if (!actor.IsSystemAdmin)
        {
            if (!_currentTenant?.TenantId.HasValue == true || user.TenantId != _currentTenant!.TenantId)
                throw new KeyNotFoundException("User not found.");

            var roles = await _userManager.GetRolesAsync(user);
            if (roles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase)))
                throw new UnauthorizedAccessException("Tenant administrators cannot access Super Admin accounts.");
        }

        return user;
    }

    private Guid? ResolveEffectiveScopeTenantId(Guid? tenantIdOverride, bool isSystemAdmin)
    {
        if (isSystemAdmin)
        {
            return tenantIdOverride ?? _currentTenant?.TenantId;
        }
        return _currentTenant?.TenantId;
    }

    private async Task<Dictionary<string, int>> CountUsersPerRoleAsync(Guid? scopeTenantId, CancellationToken cancellationToken)
    {
        var usersQuery = _userManager.Users.AsNoTracking();
        if (scopeTenantId.HasValue)
            usersQuery = usersQuery.Where(u => u.TenantId == scopeTenantId.Value);

        var userIds = await usersQuery.Select(u => u.Id).ToListAsync(cancellationToken);
        var userIdSet = userIds.ToHashSet(StringComparer.Ordinal);

        var userRoles = await _context.UserRoles
            .AsNoTracking()
            .Where(ur => userIdSet.Contains(ur.UserId))
            .ToListAsync(cancellationToken);

        return userRoles
            .GroupBy(ur => ur.RoleId)
            .ToDictionary(g => g.Key, g => g.Count());
    }

    private async Task ExecuteAtomicallyAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
        {
            await action();
            return;
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        await action();
        await transaction.CommitAsync(cancellationToken);
    }

    private static string BuildFullName(AppUser user)
    {
        var full = $"{user.FirstName} {user.LastName}".Trim();
        return !string.IsNullOrWhiteSpace(full) ? full : (user.UserName ?? user.Email ?? user.Id);
    }

    private static int GetRoleSortOrder(string roleName) => roleName.ToLowerInvariant() switch
    {
        "systemadmin" => 0,
        "admin" => 1,
        "manager" => 2,
        "sales" => 3,
        "user" => 4,
        _ => 10
    };
}

