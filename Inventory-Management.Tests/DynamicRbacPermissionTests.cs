using System.Security.Claims;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Permission;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Services;
using Inventory_Management.Domain.Constants;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Inventory_Management.Tests;

public class DynamicRbacPermissionTests : IDisposable
{
    private readonly string _dbName = $"RbacTest_{Guid.NewGuid():N}";
    private readonly AppDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly UserManager<AppUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly Guid _tenantA = Guid.NewGuid();
    private readonly Guid _tenantB = Guid.NewGuid();

    public DynamicRbacPermissionTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(_dbName)
            .Options;

        _db = new AppDbContext(options, new CurrentTenant());
        _cache = new MemoryCache(new MemoryCacheOptions());

        var userStore = new UserStore<AppUser>(_db);
        _userManager = new UserManager<AppUser>(
            userStore,
            Options.Create(new IdentityOptions()),
            new PasswordHasher<AppUser>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!,
            NullLogger<UserManager<AppUser>>.Instance);

        var roleStore = new RoleStore<IdentityRole>(_db);
        _roleManager = new RoleManager<IdentityRole>(
            roleStore,
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            NullLogger<RoleManager<IdentityRole>>.Instance);
    }

    public void Dispose()
    {
        _userManager.Dispose();
        _roleManager.Dispose();
        _cache.Dispose();
        _db.Dispose();
    }

    private PermissionService CreateService(Guid? tenantId, IMemoryCache? cacheOverride = null)
    {
        var currentTenant = new CurrentTenant();
        if (tenantId.HasValue)
            currentTenant.SetTenant(tenantId.Value);

        return new PermissionService(
            _db,
            _userManager,
            _roleManager,
            cacheOverride ?? _cache,
            currentTenant);
    }

    private async Task<AppUser> CreateUserAsync(string email, string role, Guid? tenantId, string first = "Test", string last = "User")
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid().ToString("D"),
            UserName = email,
            Email = email,
            FirstName = first,
            LastName = last,
            TenantId = tenantId,
            EmailConfirmed = true
        };
        var res = await _userManager.CreateAsync(user, "Password123!");
        Assert.True(res.Succeeded, string.Join(", ", res.Errors.Select(e => e.Description)));
        var roleRes = await _userManager.AddToRoleAsync(user, role);
        Assert.True(roleRes.Succeeded, string.Join(", ", roleRes.Errors.Select(e => e.Description)));
        return user;
    }

    private static PermissionActorContext ActorFor(AppUser user, bool isSysAdmin, params string[] roles)
        => new(user.Id, $"{user.FirstName} {user.LastName}".Trim(), user.Email, user.TenantId, isSysAdmin, roles);

    private static async Task<bool> CheckPolicyAsync(IPermissionService service, string userId, params string[] codes)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId)
        ], "TestAuth"));
        var requirement = new PermissionRequirement(codes);
        var authContext = new AuthorizationHandlerContext([requirement], principal, null);
        var handler = new PermissionAuthorizationHandler(service);
        await handler.HandleAsync(authContext);
        return authContext.HasSucceeded;
    }

    [Fact]
    public async Task Scenario1_To_4_GrantAndRevokeAddProducts_EnforcedImmediatelyAndViaHandler()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var admin = await CreateUserAsync("admin@a.com", AppRoles.Admin, _tenantA, "Acme", "Admin");
        var sales = await CreateUserAsync("sales@a.com", AppRoles.Sales, _tenantA, "Acme", "Sales");
        var svc = CreateService(_tenantA);
        var actor = ActorFor(admin, false, AppRoles.Admin);

        // Baseline: Sales cannot add or delete products
        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Products.Create));
        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Products.Delete));

        // 1. Grant Add Products
        var granted = await svc.UpdateUserPermissionsAsync(
            sales.Id,
            new UpdateUserPermissionsRequestDto
            {
                Changes = [new UserPermissionChangeDto { PermissionCode = Permissions.Products.Create, State = PermissionOverrideState.Grant }],
                Reason = "Trusted to add new catalog items"
            },
            actor);

        // 2. Can add products, still cannot delete
        Assert.True(await CheckPolicyAsync(svc, sales.Id, Permissions.Products.Create));
        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Products.Delete));
        Assert.Equal(1, granted.GrantedOverridesCount);

        // 3. Revoke Add Products
        await svc.UpdateUserPermissionsAsync(
            sales.Id,
            new UpdateUserPermissionsRequestDto
            {
                Changes = [new UserPermissionChangeDto { PermissionCode = Permissions.Products.Create, State = PermissionOverrideState.Revoke }],
                Reason = "Responsibility reassigned"
            },
            actor);

        // 4. Immediately denied including direct API authorization handler check
        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Products.Create));

        // Audit logs recorded both actions
        var logs = await svc.GetAuditLogsAsync(new PermissionAuditFilterDto { TargetUserId = sales.Id }, false);
        Assert.Equal(2, logs.TotalCount);
        Assert.Contains(logs.Items, l => l.Action == "Grant" && l.PermissionCode == Permissions.Products.Create && l.ActorUserId == admin.Id);
        Assert.Contains(logs.Items, l => l.Action == "Revoke" && l.PermissionCode == Permissions.Products.Create && l.ActorUserId == admin.Id);
    }

    [Fact]
    public async Task Scenario5_OneSalesUserHasExtraPermissions_AnotherRetainsDefaults()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var admin = await CreateUserAsync("admin@a.com", AppRoles.Admin, _tenantA);
        var sales1 = await CreateUserAsync("sales1@a.com", AppRoles.Sales, _tenantA, "Sales", "One");
        var sales2 = await CreateUserAsync("sales2@a.com", AppRoles.Sales, _tenantA, "Sales", "Two");
        var svc = CreateService(_tenantA);
        var actor = ActorFor(admin, false, AppRoles.Admin);

        await svc.UpdateUserPermissionsAsync(
            sales1.Id,
            new UpdateUserPermissionsRequestDto
            {
                Changes =
                [
                    new() { PermissionCode = Permissions.Products.Create, State = PermissionOverrideState.Grant },
                    new() { PermissionCode = Permissions.Purchases.Create, State = PermissionOverrideState.Grant },
                    new() { PermissionCode = Permissions.Categories.Create, State = PermissionOverrideState.Grant },
                    new() { PermissionCode = Permissions.Inventory.Adjust, State = PermissionOverrideState.Grant }
                ]
            },
            actor);

        Assert.True(await svc.HasPermissionAsync(sales1.Id, Permissions.Products.Create));
        Assert.True(await svc.HasPermissionAsync(sales1.Id, Permissions.Purchases.Create));
        Assert.True(await svc.HasPermissionAsync(sales1.Id, Permissions.Categories.Create));
        Assert.True(await svc.HasPermissionAsync(sales1.Id, Permissions.Inventory.Adjust));

        Assert.False(await svc.HasPermissionAsync(sales2.Id, Permissions.Products.Create));
        Assert.False(await svc.HasPermissionAsync(sales2.Id, Permissions.Purchases.Create));
        Assert.False(await svc.HasPermissionAsync(sales2.Id, Permissions.Categories.Create));
        Assert.False(await svc.HasPermissionAsync(sales2.Id, Permissions.Inventory.Adjust));

        // Filter users by permission returns only sales1 among Sales users
        var filtered = await svc.GetUsersPagedAsync(new PermissionUserFilterDto
        {
            Role = AppRoles.Sales,
            Permission = Permissions.Purchases.Create
        }, false);
        Assert.Single(filtered.Items);
        Assert.Equal(sales1.Id, filtered.Items[0].Id);
    }

    [Fact]
    public async Task Scenario6_StockAdjustmentOnly_DoesNotGrantOtherInventoryPermissions()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var admin = await CreateUserAsync("admin@a.com", AppRoles.Admin, _tenantA);
        var sales = await CreateUserAsync("sales@a.com", AppRoles.Sales, _tenantA);
        var svc = CreateService(_tenantA);

        await svc.UpdateUserPermissionsAsync(
            sales.Id,
            new UpdateUserPermissionsRequestDto
            {
                Changes = [new() { PermissionCode = Permissions.Inventory.Adjust, State = PermissionOverrideState.Grant }]
            },
            ActorFor(admin, false, AppRoles.Admin));

        Assert.True(await CheckPolicyAsync(svc, sales.Id, Permissions.Inventory.Adjust));
        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Inventory.View));
        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Inventory.ViewMovements));
        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Reports.ViewInventory));
    }

    [Fact]
    public async Task Scenario7_And_8_PurchaseAndPermissionManagementDeniedForUnauthorizedUsers()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var sales = await CreateUserAsync("sales@a.com", AppRoles.Sales, _tenantA);
        var manager = await CreateUserAsync("manager@a.com", AppRoles.Manager, _tenantA);
        var svc = CreateService(_tenantA);

        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Purchases.Create));
        Assert.False(await CheckPolicyAsync(svc, sales.Id, Permissions.Users.ManagePermissions));
        Assert.False(await CheckPolicyAsync(svc, manager.Id, Permissions.Users.ManagePermissions));
        Assert.True(await CheckPolicyAsync(svc, manager.Id, Permissions.Purchases.Create));
    }

    [Fact]
    public async Task Scenario9_PermissionChangesPersistAcrossFreshServiceAndCache()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var admin = await CreateUserAsync("admin@a.com", AppRoles.Admin, _tenantA);
        var sales = await CreateUserAsync("sales@a.com", AppRoles.Sales, _tenantA);

        var svc1 = CreateService(_tenantA);
        await svc1.UpdateUserPermissionsAsync(
            sales.Id,
            new UpdateUserPermissionsRequestDto
            {
                Changes =
                [
                    new() { PermissionCode = Permissions.Suppliers.Create, State = PermissionOverrideState.Grant },
                    new() { PermissionCode = Permissions.Customers.Create, State = PermissionOverrideState.Revoke }
                ]
            },
            ActorFor(admin, false, AppRoles.Admin));

        // Simulate logout/login with a brand-new cache and service instance
        using var freshCache = new MemoryCache(new MemoryCacheOptions());
        var svc2 = CreateService(_tenantA, freshCache);

        Assert.True(await svc2.HasPermissionAsync(sales.Id, Permissions.Suppliers.Create));
        Assert.False(await svc2.HasPermissionAsync(sales.Id, Permissions.Customers.Create));
    }

    [Fact]
    public async Task Scenario10_ExistingRolesRetainDefaults_AndSystemAdminHasFullAccess()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var sysAdmin = await CreateUserAsync("sys@ims.com", AppRoles.SystemAdmin, null);
        var admin = await CreateUserAsync("admin@a.com", AppRoles.Admin, _tenantA);
        var manager = await CreateUserAsync("mgr@a.com", AppRoles.Manager, _tenantA);
        var sales = await CreateUserAsync("sales@a.com", AppRoles.Sales, _tenantA);
        var svc = CreateService(null);

        // Tenantless SystemAdmin has full system access except tenant-scoped expense tracker
        Assert.True(await svc.HasPermissionAsync(sysAdmin.Id, Permissions.Users.ManagePermissions));
        Assert.True(await svc.HasPermissionAsync(sysAdmin.Id, Permissions.Products.Delete));
        Assert.False(await svc.HasPermissionAsync(sysAdmin.Id, Permissions.Expenses.View));

        // Admin has all tenant permissions including expenses
        Assert.True(await svc.HasPermissionAsync(admin.Id, Permissions.Users.ManagePermissions));
        Assert.True(await svc.HasPermissionAsync(admin.Id, Permissions.Products.Delete));
        Assert.True(await svc.HasPermissionAsync(admin.Id, Permissions.Expenses.View));

        // Manager defaults
        Assert.True(await svc.HasPermissionAsync(manager.Id, Permissions.Products.Create));
        Assert.True(await svc.HasPermissionAsync(manager.Id, Permissions.Inventory.Adjust));
        Assert.False(await svc.HasPermissionAsync(manager.Id, Permissions.Products.Delete));
        Assert.False(await svc.HasPermissionAsync(manager.Id, Permissions.Users.ManagePermissions));

        // Sales defaults
        Assert.True(await svc.HasPermissionAsync(sales.Id, Permissions.Products.View));
        Assert.True(await svc.HasPermissionAsync(sales.Id, Permissions.Sales.Create));
        Assert.True(await svc.HasPermissionAsync(sales.Id, Permissions.Customers.Create));
        Assert.True(await svc.HasPermissionAsync(sales.Id, Permissions.Expenses.View));
        Assert.False(await svc.HasPermissionAsync(sales.Id, Permissions.Products.Create));
        Assert.False(await svc.HasPermissionAsync(sales.Id, Permissions.Sales.ViewAll));
    }

    [Fact]
    public async Task RoleOverride_IsTenantIsolated_AndExplicitUserOverrideWins()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var adminA = await CreateUserAsync("admin@a.com", AppRoles.Admin, _tenantA);
        var salesA1 = await CreateUserAsync("sales1@a.com", AppRoles.Sales, _tenantA);
        var salesA2 = await CreateUserAsync("sales2@a.com", AppRoles.Sales, _tenantA);
        var salesB = await CreateUserAsync("sales@b.com", AppRoles.Sales, _tenantB);

        var svcA = CreateService(_tenantA);
        var svcB = CreateService(_tenantB);
        var salesRole = await _roleManager.FindByNameAsync(AppRoles.Sales);
        Assert.NotNull(salesRole);

        // Tenant A enables products.create for Sales role
        await svcA.UpdateRolePermissionsAsync(
            salesRole!.Id,
            new UpdateRolePermissionsRequestDto
            {
                Changes = [new() { PermissionCode = Permissions.Products.Create, IsGranted = true }]
            },
            ActorFor(adminA, false, AppRoles.Admin),
            null);

        // Both Tenant A sales users inherit it; Tenant B is completely unaffected!
        Assert.True(await svcA.HasPermissionAsync(salesA1.Id, Permissions.Products.Create));
        Assert.True(await svcA.HasPermissionAsync(salesA2.Id, Permissions.Products.Create));
        Assert.False(await svcB.HasPermissionAsync(salesB.Id, Permissions.Products.Create));

        // Explicitly revoke for salesA2 — overrides role allow
        await svcA.UpdateUserPermissionsAsync(
            salesA2.Id,
            new UpdateUserPermissionsRequestDto
            {
                Changes = [new() { PermissionCode = Permissions.Products.Create, State = PermissionOverrideState.Revoke }]
            },
            ActorFor(adminA, false, AppRoles.Admin));

        Assert.True(await svcA.HasPermissionAsync(salesA1.Id, Permissions.Products.Create));
        Assert.False(await svcA.HasPermissionAsync(salesA2.Id, Permissions.Products.Create));
    }

    [Fact]
    public async Task SecurityGuards_BlockSelfEdit_ProtectedAdminRevoke_AndLastAdminDemotion()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var admin = await CreateUserAsync("onlyadmin@a.com", AppRoles.Admin, _tenantA);
        var admin2 = await CreateUserAsync("admin2@a.com", AppRoles.Admin, _tenantA);
        var sysAdmin = await CreateUserAsync("sys@ims.com", AppRoles.SystemAdmin, null);
        var svc = CreateService(_tenantA);

        // Cannot modify own permissions
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            svc.UpdateUserPermissionsAsync(
                admin.Id,
                new UpdateUserPermissionsRequestDto
                {
                    Changes = [new() { PermissionCode = Permissions.Products.Delete, State = PermissionOverrideState.Revoke }]
                },
                ActorFor(admin, false, AppRoles.Admin)));

        // Cannot revoke protected permission from Admin role
        var adminRole = await _roleManager.FindByNameAsync(AppRoles.Admin);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.UpdateRolePermissionsAsync(
                adminRole!.Id,
                new UpdateRolePermissionsRequestDto
                {
                    Changes = [new() { PermissionCode = Permissions.Users.ManagePermissions, IsGranted = false }]
                },
                ActorFor(admin, false, AppRoles.Admin),
                null));

        // Tenant Admin cannot modify SystemAdmin account
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            svc.UpdateUserPermissionsAsync(
                sysAdmin.Id,
                new UpdateUserPermissionsRequestDto
                {
                    Changes = [new() { PermissionCode = Permissions.Products.Delete, State = PermissionOverrideState.Revoke }]
                },
                ActorFor(admin, false, AppRoles.Admin)));

        // Revoking permissions.manage from admin2 succeeds when admin still has it
        await svc.UpdateUserPermissionsAsync(
            admin2.Id,
            new UpdateUserPermissionsRequestDto
            {
                Changes = [new() { PermissionCode = Permissions.Users.ManagePermissions, State = PermissionOverrideState.Revoke }]
            },
            ActorFor(admin, false, AppRoles.Admin));

        // Removing permissions.manage from the last active admin (even by SystemAdmin) is blocked!
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.UpdateUserPermissionsAsync(
                admin.Id,
                new UpdateUserPermissionsRequestDto
                {
                    Changes = [new() { PermissionCode = Permissions.Users.ManagePermissions, State = PermissionOverrideState.Revoke }]
                },
                ActorFor(sysAdmin, true, AppRoles.SystemAdmin)));
    }

    [Fact]
    public async Task LockedOutUser_ImmediatelyLosesPermissionsEvenWithWarmCache()
    {
        await PermissionSeeder.SeedPermissionsAsync(_db, _roleManager);
        var sales = await CreateUserAsync("sales@a.com", AppRoles.Sales, _tenantA);
        var svc = CreateService(_tenantA);

        Assert.True(await svc.HasPermissionAsync(sales.Id, Permissions.Sales.Create));

        await _userManager.SetLockoutEnabledAsync(sales, true);
        await _userManager.SetLockoutEndDateAsync(sales, DateTimeOffset.UtcNow.AddDays(1));

        Assert.False(await svc.HasPermissionAsync(sales.Id, Permissions.Sales.Create));
    }
}

