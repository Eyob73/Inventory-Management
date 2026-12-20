using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Inventory_Management.Api.Hubs;
using Inventory_Management.Api.Services;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Features.BottleInventory.Commands;
using Inventory_Management.Application.Features.CustomerBottles.Commands;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Persistence.Repositories;
using Inventory_Management.Infrastructure.Services;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Inventory_Management.Tests;

public class SignalRAndNotificationIntegrationTests
{
    private sealed class PassthroughUnitOfWork(AppDbContext db) : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => db.SaveChangesAsync(cancellationToken);
        public async Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken cancellationToken = default) => await operation();
    }

    private static AppDbContext CreateDbContext(string dbName, Guid? tenantId)
    {
        var currentTenant = new CurrentTenant();
        if (tenantId.HasValue)
            currentTenant.SetTenant(tenantId.Value);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;

        return new AppDbContext(options, currentTenant);
    }

    private static Mock<UserManager<AppUser>> CreateUserManagerMock()
    {
        var store = new Mock<IUserStore<AppUser>>();
        return new Mock<UserManager<AppUser>>(
            store.Object, null!, null!, null!, null!, null!, null!, null!, null!);
    }

    [Fact]
    public void NotificationHub_RequiresAuthorize_AndExposesNoUnauthorizedGroupJoinMethods()
    {
        var authAttr = typeof(NotificationHub).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);

        // Clients must NEVER be able to call arbitrary group-joining hub RPCs
        var publicMethods = typeof(NotificationHub)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .ToList();

        Assert.DoesNotContain(publicMethods, m => m.Contains("Join", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(publicMethods, m => m.Contains("Group", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(publicMethods, m => m.Contains("Subscribe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task NotificationHub_OnConnectedAsync_AddsTenantUserAndRoleGroups_AndSupportsMultipleConnections()
    {
        var dbName = Guid.NewGuid().ToString();
        var tenantId = Guid.NewGuid();
        await using var db = CreateDbContext(dbName, null);
        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = "Alpha Beverage",
            Code = "alpha",
            IsActive = true,
            Status = TenantStatus.Active,
        });
        await db.SaveChangesAsync();

        var user = new AppUser
        {
            Id = "user-1",
            Email = "manager@alpha.et",
            TenantId = tenantId,
        };

        var userManagerMock = CreateUserManagerMock();
        userManagerMock.Setup(m => m.FindByIdAsync("user-1")).ReturnsAsync(user);
        userManagerMock.Setup(m => m.IsLockedOutAsync(user)).ReturnsAsync(false);
        userManagerMock.Setup(m => m.GetRolesAsync(user)).ReturnsAsync(new List<string> { "Manager" });

        var tracker = new NotificationConnectionTracker();
        var joinedGroups = new List<(string ConnId, string Group)>();
        var groupsMock = new Mock<IGroupManager>();
        groupsMock
            .Setup(g => g.AddToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((cid, grp, _) => joinedGroups.Add((cid, grp)))
            .Returns(Task.CompletedTask);

        static HubCallerContext CreateContext(string connectionId, string userId, Guid tid)
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, userId),
                new Claim("TenantId", tid.ToString()),
                new Claim(ClaimTypes.Role, "Manager"),
            }, "Bearer"));

            var ctxMock = new Mock<HubCallerContext>();
            ctxMock.SetupGet(c => c.ConnectionId).Returns(connectionId);
            ctxMock.SetupGet(c => c.User).Returns(principal);
            ctxMock.SetupGet(c => c.ConnectionAborted).Returns(CancellationToken.None);
            return ctxMock.Object;
        }

        // First active device connection
        var hub1 = new NotificationHub(userManagerMock.Object, db, tracker, NullLogger<NotificationHub>.Instance)
        {
            Context = CreateContext("conn-phone", "user-1", tenantId),
            Groups = groupsMock.Object,
        };
        await hub1.OnConnectedAsync();

        // Second concurrent device connection for same user
        var hub2 = new NotificationHub(userManagerMock.Object, db, tracker, NullLogger<NotificationHub>.Instance)
        {
            Context = CreateContext("conn-web", "user-1", tenantId),
            Groups = groupsMock.Object,
        };
        await hub2.OnConnectedAsync();

        Assert.Equal(2, tracker.GetUserConnectionCount(tenantId, "user-1"));
        Assert.Contains(("conn-phone", NotificationHubGroups.User(tenantId, "user-1")), joinedGroups);
        Assert.Contains(("conn-web", NotificationHubGroups.User(tenantId, "user-1")), joinedGroups);
        Assert.Contains(("conn-phone", NotificationHubGroups.Tenant(tenantId)), joinedGroups);
        Assert.Contains(("conn-phone", NotificationHubGroups.TenantRole(tenantId, "Manager")), joinedGroups);

        // Disconnecting one device leaves the second active
        await hub1.OnDisconnectedAsync(null);
        Assert.Equal(1, tracker.GetUserConnectionCount(tenantId, "user-1"));

        await hub2.OnDisconnectedAsync(null);
        Assert.Equal(0, tracker.GetUserConnectionCount(tenantId, "user-1"));
    }

    [Fact]
    public async Task NotificationHub_OnConnectedAsync_AbortsSuspendedTenantOrClaimMismatch()
    {
        var dbName = Guid.NewGuid().ToString();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        await using var db = CreateDbContext(dbName, null);
        db.Tenants.Add(new Tenant
        {
            Id = tenantA,
            Name = "Suspended Tenant",
            Code = "susp",
            IsActive = false,
            Status = TenantStatus.Suspended,
        });
        db.Tenants.Add(new Tenant
        {
            Id = tenantB,
            Name = "Active Tenant",
            Code = "actv",
            IsActive = true,
            Status = TenantStatus.Active,
        });
        await db.SaveChangesAsync();

        var tracker = new NotificationConnectionTracker();
        var groupsMock = new Mock<IGroupManager>();

        // 1. Suspended tenant -> aborted
        var userA = new AppUser { Id = "user-a", TenantId = tenantA };
        var umMock = CreateUserManagerMock();
        umMock.Setup(m => m.FindByIdAsync("user-a")).ReturnsAsync(userA);
        umMock.Setup(m => m.IsLockedOutAsync(userA)).ReturnsAsync(false);
        umMock.Setup(m => m.GetRolesAsync(userA)).ReturnsAsync(new List<string> { "Admin" });

        var abortedA = false;
        var ctxA = new Mock<HubCallerContext>();
        ctxA.SetupGet(c => c.ConnectionId).Returns("conn-a");
        ctxA.SetupGet(c => c.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "user-a"),
            new Claim("TenantId", tenantA.ToString()),
        }, "Bearer")));
        ctxA.Setup(c => c.Abort()).Callback(() => abortedA = true);

        var hubA = new NotificationHub(umMock.Object, db, tracker, NullLogger<NotificationHub>.Instance)
        {
            Context = ctxA.Object,
            Groups = groupsMock.Object,
        };
        await hubA.OnConnectedAsync();

        Assert.True(abortedA);
        Assert.Equal(0, tracker.GetTotalConnectionCount());

        // 2. Spoofed TenantId claim mismatch -> aborted
        var userB = new AppUser { Id = "user-b", TenantId = tenantB };
        umMock.Setup(m => m.FindByIdAsync("user-b")).ReturnsAsync(userB);
        umMock.Setup(m => m.IsLockedOutAsync(userB)).ReturnsAsync(false);
        umMock.Setup(m => m.GetRolesAsync(userB)).ReturnsAsync(new List<string> { "Admin" });

        var abortedB = false;
        var ctxB = new Mock<HubCallerContext>();
        ctxB.SetupGet(c => c.ConnectionId).Returns("conn-b");
        ctxB.SetupGet(c => c.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "user-b"),
            new Claim("TenantId", tenantA.ToString()), // Mismatch!
        }, "Bearer")));
        ctxB.Setup(c => c.Abort()).Callback(() => abortedB = true);

        var hubB = new NotificationHub(umMock.Object, db, tracker, NullLogger<NotificationHub>.Instance)
        {
            Context = ctxB.Object,
            Groups = groupsMock.Object,
        };
        await hubB.OnConnectedAsync();

        Assert.True(abortedB);
        groupsMock.Verify(g => g.AddToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SignalRNotificationDispatcher_RoutesStrictlyToTenantUserGroup()
    {
        var tenantId = Guid.NewGuid();
        var clientMock = new Mock<INotificationClient>();
        var clientsMock = new Mock<IHubClients<INotificationClient>>();
        var hubMock = new Mock<IHubContext<NotificationHub, INotificationClient>>();

        var expectedGroup = NotificationHubGroups.User(tenantId, "user-42");
        clientsMock.Setup(c => c.Group(expectedGroup)).Returns(clientMock.Object);
        hubMock.SetupGet(h => h.Clients).Returns(clientsMock.Object);

        var dispatcher = new SignalRNotificationDispatcher(hubMock.Object, NullLogger<SignalRNotificationDispatcher>.Instance);
        var dto = new NotificationDto
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = "user-42",
            Title = "Sale Completed",
            Message = "Sale #1001 done",
            Type = "info",
            Timestamp = DateTime.UtcNow,
        };

        await dispatcher.SendToUserAsync("user-42", dto);

        clientsMock.Verify(c => c.Group(expectedGroup), Times.Once);
        clientsMock.Verify(c => c.All, Times.Never);
        clientMock.Verify(c => c.ReceiveNotification(dto), Times.Once);
    }

    [Fact]
    public async Task NotificationService_IsolatesDispatchFailures_AndNeverBroadcastsCrossTenant()
    {
        var dbName = Guid.NewGuid().ToString();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        await using var db = CreateDbContext(dbName, tenantA);

        var currentTenant = new CurrentTenant();
        currentTenant.SetTenant(tenantA);

        var repo = new GenericRepository<Notification>(db);
        var uow = new UnitOfWork(db);
        var dispatcherMock = new Mock<INotificationDispatcher>();
        dispatcherMock
            .Setup(d => d.SendToUserAsync("user-a1", It.IsAny<NotificationDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated SignalR socket drop"));

        var webPushMock = new Mock<IWebPushService>();
        var userManagerMock = CreateUserManagerMock();
        var userA1 = new AppUser { Id = "user-a1", TenantId = tenantA };
        var userA2 = new AppUser { Id = "user-a2", TenantId = tenantA };
        var userB1 = new AppUser { Id = "user-b1", TenantId = tenantB };

        userManagerMock.Setup(m => m.FindByIdAsync("user-a1")).ReturnsAsync(userA1);
        userManagerMock.Setup(m => m.FindByIdAsync("user-a2")).ReturnsAsync(userA2);
        userManagerMock.Setup(m => m.FindByIdAsync("user-b1")).ReturnsAsync(userB1);
        userManagerMock.Setup(m => m.IsLockedOutAsync(It.IsAny<AppUser>())).ReturnsAsync(false);
        userManagerMock.Setup(m => m.GetUsersInRoleAsync("Admin"))
            .ReturnsAsync(new List<AppUser> { userA1, userA2, userB1 });

        var service = new NotificationService(
            repo,
            dispatcherMock.Object,
            webPushMock.Object,
            userManagerMock.Object,
            uow,
            currentTenant,
            NullLogger<NotificationService>.Instance);

        var input = new NotificationDto
        {
            Title = "Low Stock Alert",
            Message = "Cola is low",
            Type = "warning",
            RelatedEntityType = "Product",
        };

        // Even though dispatcher throws for user-a1, user-a2 still receives notification and user-b1 is filtered out!
        await service.SendToRolesAsync(new[] { "Admin" }, input);

        var saved = await db.Notifications.ToListAsync();
        Assert.Equal(2, saved.Count);
        Assert.All(saved, n => Assert.Equal(tenantA, n.TenantId));
        Assert.Contains(saved, n => n.UserId == "user-a1");
        Assert.Contains(saved, n => n.UserId == "user-a2");
        Assert.DoesNotContain(saved, n => n.UserId == "user-b1");
        Assert.NotEqual(saved[0].Id, saved[1].Id);

        dispatcherMock.Verify(
            d => d.SendToUserAsync("user-a2", It.Is<NotificationDto>(x => x.UserId == "user-a2" && x.TenantId == tenantA), It.IsAny<CancellationToken>()),
            Times.Once);
        dispatcherMock.Verify(
            d => d.SendToUserAsync("user-b1", It.IsAny<NotificationDto>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // Direct cross-tenant delivery is rejected
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.SendToUserAsync("user-b1", new NotificationDto { Title = "Leak", Message = "No" }));
    }

    [Fact]
    public async Task NotificationService_GetSince_And_Announcements_EnforceTenantAndTimestamps()
    {
        var dbName = Guid.NewGuid().ToString();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        await using var db = CreateDbContext(dbName, tenantA);

        var tOld = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var tNew = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        db.Notifications.AddRange(
            new Notification { Id = Guid.NewGuid(), TenantId = tenantA, UserId = "user-a1", Title = "Old", Message = "Old", Type = "info", CreatedAt = tOld },
            new Notification { Id = Guid.NewGuid(), TenantId = tenantA, UserId = "user-a1", Title = "Recent", Message = "Missed", Type = "warning", CreatedAt = tNew }
        );
        await db.SaveChangesAsync();

        var currentTenant = new CurrentTenant();
        currentTenant.SetTenant(tenantA);
        var umMock = CreateUserManagerMock();
        var service = new NotificationService(
            new GenericRepository<Notification>(db),
            Mock.Of<INotificationDispatcher>(),
            Mock.Of<IWebPushService>(),
            umMock.Object,
            new UnitOfWork(db),
            currentTenant);

        var sinceList = (await service.GetUserNotificationsSinceAsync("user-a1", tOld.AddMinutes(1))).ToList();
        Assert.Single(sinceList);
        Assert.Equal("Recent", sinceList[0].Title);
        Assert.Equal(sinceList[0].Id, sinceList[0].NotificationId);
        Assert.Equal(tNew, sinceList[0].CreatedAt);

        // Tenant Admin cannot target another tenant for announcements
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.SendAnnouncementAsync(
                "user-a1",
                isSystemAdmin: false,
                targetTenantId: tenantA,
                new CreateAnnouncementDto { Title = "Hi", Message = "Cross", TenantId = tenantB }));
    }

    [Fact]
    public async Task BusinessOperations_CancelSale_AdjustStock_ReturnBottle_EmitExpectedNotifications()
    {
        var tenantId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var bottleTypeId = Guid.NewGuid();

        var sentNotifications = new List<(IEnumerable<string> Roles, NotificationDto Dto)>();
        var nsMock = new Mock<INotificationService>();
        nsMock
            .Setup(n => n.SendToRolesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<NotificationDto>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<string>, NotificationDto, CancellationToken>((roles, dto, _) => sentNotifications.Add((roles, dto)))
            .Returns(Task.CompletedTask);

        var currentTenant = new CurrentTenant();
        currentTenant.SetTenant(tenantId);

        // 1. Sale cancelled -> notifies Admin & Manager
        var saleRepoMock = new Mock<ISaleRepository>();
        saleRepoMock.Setup(r => r.GetWithItemsByIdAsync(saleId)).ReturnsAsync(new Sale
        {
            Id = saleId,
            SaleNumber = "SAL-500",
            Status = "Completed",
            UserId = "cashier-1",
            SaleItems = new List<SaleItem> { new() { ProductId = productId, Quantity = 2 } },
        });
        var uowMock = new Mock<IUnitOfWork>();
        uowMock.Setup(u => u.ExecuteInTransactionAsync(It.IsAny<Func<Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<Task>, CancellationToken>((op, _) => op());

        var saleService = new SaleService(
            saleRepoMock.Object,
            Mock.Of<IGenericRepository<Product>>(),
            Mock.Of<IGenericRepository<Customer>>(),
            Mock.Of<IGenericRepository<PaymentVerification>>(),
            Mock.Of<IInventoryService>(),
            uowMock.Object,
            nsMock.Object,
            null!,
            currentTenant,
            Mock.Of<IMediator>());

        await saleService.CancelSaleAsync(saleId, "mgr-1", "Manager");
        Assert.Contains(sentNotifications, x => x.Dto.Title == "Sale Cancelled" && x.Dto.RelatedEntityId == saleId);

        // 2. Inventory stock adjustment -> notifies Admin & Manager
        var prodRepoMock = new Mock<IGenericRepository<Product>>();
        prodRepoMock.Setup(r => r.GetByIdAsync(productId)).ReturnsAsync(new Product
        {
            Id = productId,
            Name = "Soda 500ml",
            QuantityInStock = 25,
            MinimumStock = 5,
        });
        var invService = new InventoryService(
            prodRepoMock.Object,
            Mock.Of<IGenericRepository<InventoryTransaction>>(),
            Mock.Of<IGenericRepository<Tenant>>(),
            currentTenant,
            uowMock.Object,
            nsMock.Object,
            null!);

        await invService.AdjustStockAsync(productId, 10, "Restock count", "mgr-1");
        Assert.Contains(sentNotifications, x => x.Dto.Title == "Stock Adjusted" && x.Dto.RelatedEntityId == productId);

        // 3. Bottle return -> notifies Admin & Manager
        var dbName = Guid.NewGuid().ToString();
        await using var db = CreateDbContext(dbName, tenantId);
        db.CustomerBottleBalances.Add(new CustomerBottleBalance
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CustomerId = customerId,
            BottleTypeId = bottleTypeId,
            Balance = 12,
            TotalDeposit = 600,
        });
        db.BottleInventories.Add(new Inventory_Management.Domain.Entities.BottleInventory
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BottleTypeId = bottleTypeId,
            WithCustomers = 12,
            EmptyBottles = 20,
        });
        await db.SaveChangesAsync();

        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = "Test Tenant",
            EnableBottleManagement = true
        });
        await db.SaveChangesAsync();

        var bottleSync = new BottleInventorySyncService(
            new GenericRepository<Inventory_Management.Domain.Entities.BottleInventory>(db),
            new GenericRepository<BottleTransaction>(db),
            new GenericRepository<CustomerBottleBalance>(db),
            new GenericRepository<Tenant>(db),
            currentTenant);

        var returnHandler = new ReturnBottleCommandHandler(
            bottleSync,
            new GenericRepository<CustomerBottleBalance>(db),
            new PassthroughUnitOfWork(db),
            nsMock.Object,
            null,
            currentTenant);

        await returnHandler.Handle(new ReturnBottleCommand
        {
            CustomerId = customerId,
            BottleTypeId = bottleTypeId,
            Quantity = 4,
            RefundAmount = 200,
            User = "mgr-1",
        }, CancellationToken.None);

        Assert.Contains(sentNotifications, x =>
            x.Dto.Title == "Bottle Return Processed" &&
            x.Dto.RelatedEntityType == "Customer" &&
            x.Dto.RelatedEntityId == customerId);
    }
}

