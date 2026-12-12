using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Inventory_Management.Api.Controllers;
using Inventory_Management.Api.Middleware;
using Inventory_Management.Application.DTOs.User;
using Inventory_Management.Application.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Inventory_Management.Tests;

public class TenantIsolationTests
{
    private static AppDbContext CreateDbContext(Guid? tenantId)
    {
        var currentTenant = new CurrentTenant();
        if (tenantId.HasValue)
        {
            currentTenant.SetTenant(tenantId.Value);
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options, currentTenant);
    }

    [Fact]
    public async Task SaveChangesAsync_RejectsSpoofedTenantIdOnCreate()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        await using var db = CreateDbContext(tenantA);

        db.Categories.Add(new Category
        {
            Id = Guid.NewGuid(),
            Name = "Cross Tenant Attempt",
            TenantId = tenantB
        });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task SaveChangesAsync_AssignsCurrentTenantWhenOmitted()
    {
        var tenantA = Guid.NewGuid();
        await using var db = CreateDbContext(tenantA);

        var cat = new Category
        {
            Id = Guid.NewGuid(),
            Name = "Valid Category",
            TenantId = null
        };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        Assert.Equal(tenantA, cat.TenantId);
    }

    [Fact]
    public async Task SaveChangesAsync_RejectsCrossTenantModification()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var dbName = Guid.NewGuid().ToString();

        var tenantCtxB = new CurrentTenant();
        tenantCtxB.SetTenant(tenantB);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;

        var categoryId = Guid.NewGuid();
        await using (var setupDb = new AppDbContext(options, tenantCtxB))
        {
            setupDb.Categories.Add(new Category { Id = categoryId, Name = "Tenant B Cat", TenantId = tenantB });
            await setupDb.SaveChangesAsync();
        }

        var tenantCtxA = new CurrentTenant();
        tenantCtxA.SetTenant(tenantA);
        await using var attackDb = new AppDbContext(options, tenantCtxA);

        var hiddenCat = await attackDb.Categories.FirstOrDefaultAsync(c => c.Id == categoryId);
        Assert.Null(hiddenCat); // Global query filter isolates Tenant B

        // Simulate forced attach / modification from Tenant A context
        var forged = new Category { Id = categoryId, Name = "Hijacked", TenantId = tenantB };
        attackDb.Attach(forged);
        attackDb.Entry(forged).State = EntityState.Modified;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => attackDb.SaveChangesAsync());
    }

    [Fact]
    public async Task UserService_CreateAndUpdate_EnforcesCurrentTenantAndBlocksEscalation()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var currentTenant = new CurrentTenant();
        currentTenant.SetTenant(tenantA);

        var userStoreMock = new Mock<IUserStore<AppUser>>();
        var userManagerMock = new Mock<UserManager<AppUser>>(
            userStoreMock.Object, null!, null!, null!, null!, null!, null!, null!, null!);
        var roleStoreMock = new Mock<IRoleStore<IdentityRole>>();
        var roleManagerMock = new Mock<RoleManager<IdentityRole>>(
            roleStoreMock.Object, null!, null!, null!, null!);

        AppUser? createdUser = null;
        userManagerMock.Setup(m => m.FindByEmailAsync(It.IsAny<string>()))
            .ReturnsAsync((AppUser?)null);
        userManagerMock.Setup(m => m.CreateAsync(It.IsAny<AppUser>(), It.IsAny<string>()))
            .Callback<AppUser, string>((u, _) => createdUser = u)
            .ReturnsAsync(IdentityResult.Success);
        userManagerMock.Setup(m => m.GetRolesAsync(It.IsAny<AppUser>()))
            .ReturnsAsync(new List<string> { "Staff" });

        var service = new UserService(userManagerMock.Object, roleManagerMock.Object, currentTenant);

        // Cross-tenant creation must fail
        var crossTenantResult = await service.CreateAsync(new CreateUserDto
        {
            Email = "evil@example.com",
            Password = "Password!1234",
            FirstName = "Evil",
            LastName = "User",
            Role = "Staff",
            TenantId = tenantB
        });
        Assert.False(crossTenantResult.Success);
        Assert.Null(createdUser);

        // SystemAdmin escalation by tenant admin must fail
        var escalationResult = await service.CreateAsync(new CreateUserDto
        {
            Email = "sys@example.com",
            Password = "Password!1234",
            FirstName = "Sys",
            LastName = "Admin",
            Role = "SystemAdmin",
            TenantId = tenantA
        });
        Assert.False(escalationResult.Success);
        Assert.Null(createdUser);

        // Omitted TenantId automatically resolves to currentTenant.TenantId
        var validResult = await service.CreateAsync(new CreateUserDto
        {
            Email = "good@example.com",
            Password = "Password!1234",
            FirstName = "Good",
            LastName = "User",
            Role = "Staff",
            TenantId = null
        });
        Assert.True(validResult.Success);
        Assert.NotNull(createdUser);
        Assert.Equal(tenantA, createdUser!.TenantId);

        // Cross-tenant GetById / Update / Delete must be denied
        var tenantBUser = new AppUser { Id = "u-b", Email = "b@example.com", TenantId = tenantB };
        userManagerMock.Setup(m => m.FindByIdAsync("u-b")).ReturnsAsync(tenantBUser);

        Assert.Null(await service.GetByIdAsync("u-b"));
        var updateB = await service.UpdateAsync("u-b", new UpdateUserDto { Email = "b@example.com", FirstName = "X", LastName = "Y" });
        Assert.False(updateB.Success);
        var deleteB = await service.DeleteAsync("u-b");
        Assert.False(deleteB.Success);
    }

    [Fact]
    public async Task TenantResolverMiddleware_NonSystemAdminWithoutTenantId_SetsEmptyGuidFailClosed()
    {
        var currentTenant = new CurrentTenant();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        await using var db = new AppDbContext(options, currentTenant);

        var nextCalled = false;
        var middleware = new TenantResolverMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = new DefaultHttpContext();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "user-no-tenant"),
                new Claim(ClaimTypes.Role, "User")
            },
            "TestAuth"));

        await middleware.InvokeAsync(context, currentTenant, db);

        Assert.True(nextCalled);
        Assert.Equal(Guid.Empty, currentTenant.TenantId);
    }

    [Fact]
    public void MultiTenantControllers_RequireAuthorizeAttribute()
    {
        var controllers = new[]
        {
            typeof(CategoriesController),
            typeof(CustomersController),
            typeof(SaleItemsController),
            typeof(ProductsController),
            typeof(ProductVariantsController),
            typeof(SalesController),
            typeof(PurchasesController),
            typeof(SuppliersController),
            typeof(InventoryController),
            typeof(NotificationsController),
            typeof(PaymentDestinationsController),
            typeof(UsersController),
        };

        foreach (var controller in controllers)
        {
            var hasAuthorize = controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Any();
            Assert.True(hasAuthorize, $"{controller.Name} must declare [Authorize] to enforce tenant resolution.");
        }
    }
}

