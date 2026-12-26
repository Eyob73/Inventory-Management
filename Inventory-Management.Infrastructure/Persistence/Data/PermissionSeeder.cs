using Inventory_Management.Domain.Constants;
using Inventory_Management.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Infrastructure.Persistence.Data;

public static class PermissionSeeder
{
    /// <summary>
    /// Idempotently synchronizes the permission catalog and global default role-permission grants.
    /// Existing tenant-level role overrides and individual user overrides are never modified or removed.
    /// </summary>
    public static async Task SeedPermissionsAsync(
        AppDbContext context,
        RoleManager<IdentityRole> roleManager,
        CancellationToken cancellationToken = default)
    {
        // Ensure standard roles exist
        foreach (var roleName in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new IdentityRole(roleName));
            }
        }

        // Upsert permission catalog metadata
        var existingPermissions = await context.Permissions
            .ToDictionaryAsync(p => p.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var catalogPermissions = new Dictionary<string, Permission>(StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;

        foreach (var def in PermissionCatalog.All)
        {
            if (!existingPermissions.TryGetValue(def.Code, out var perm))
            {
                perm = new Permission
                {
                    Id = Guid.NewGuid(),
                    Code = def.Code,
                    Name = def.Name,
                    Description = def.Description,
                    Category = def.Category,
                    CategoryKey = def.CategoryKey,
                    CategoryOrder = def.CategoryOrder,
                    DisplayOrder = def.DisplayOrder,
                    IsSystemOnly = def.IsSystemOnly,
                    IsActive = true,
                    CreatedAt = now
                };
                await context.Permissions.AddAsync(perm, cancellationToken);
            }
            else
            {
                perm.Name = def.Name;
                perm.Description = def.Description;
                perm.Category = def.Category;
                perm.CategoryKey = def.CategoryKey;
                perm.CategoryOrder = def.CategoryOrder;
                perm.DisplayOrder = def.DisplayOrder;
                perm.IsSystemOnly = def.IsSystemOnly;
                perm.IsActive = true;
            }

            catalogPermissions[def.Code] = perm;
        }

        await context.SaveChangesAsync(cancellationToken);

        // Seed global default role permissions (TenantId == null) ONLY if missing
        var rolesByName = await roleManager.Roles
            .Where(r => r.Name != null)
            .ToListAsync(cancellationToken);

        var roleLookup = rolesByName
            .ToDictionary(r => r.Name!, r => r.Id, StringComparer.OrdinalIgnoreCase);

        var existingGlobalKeys = await context.RolePermissions
            .Where(rp => rp.TenantId == null)
            .Select(rp => new { rp.RoleId, rp.PermissionId })
            .ToListAsync(cancellationToken);

        var existingKeySet = existingGlobalKeys
            .Select(k => $"{k.RoleId}:{k.PermissionId:D}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var toAdd = new List<RolePermission>();

        foreach (var def in PermissionCatalog.All)
        {
            var perm = catalogPermissions[def.Code];
            foreach (var roleName in AppRoles.All)
            {
                if (!roleLookup.TryGetValue(roleName, out var roleId))
                    continue;

                var key = $"{roleId}:{perm.Id:D}";
                if (existingKeySet.Contains(key))
                    continue;

                var shouldGrant = string.Equals(roleName, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase)
                    || def.DefaultRoles.Any(r => string.Equals(r, roleName, StringComparison.OrdinalIgnoreCase));

                if (!shouldGrant)
                    continue;

                toAdd.Add(new RolePermission
                {
                    Id = Guid.NewGuid(),
                    TenantId = null,
                    RoleId = roleId,
                    PermissionId = perm.Id,
                    IsGranted = true,
                    CreatedAt = now,
                    UpdatedAt = now,
                    UpdatedByUserId = "system-seed"
                });
                existingKeySet.Add(key);
            }
        }

        if (toAdd.Count > 0)
        {
            await context.RolePermissions.AddRangeAsync(toAdd, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
    }
}

