using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Persistence.Repositories;
using Inventory_Management.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Inventory_Management.Tests;

public class NotificationServiceTests
{
    private static AppDbContext CreateDbContext(string dbName, Guid? tenantId)
    {
        var currentTenant = new CurrentTenant();
        if (tenantId.HasValue)
        {
            currentTenant.SetTenant(tenantId.Value);
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;

        return new AppDbContext(options, currentTenant);
    }

    private static NotificationService CreateService(
        AppDbContext db,
        Guid tenantId,
        Mock<INotificationDispatcher>? dispatcherMock = null)
    {
        var currentTenant = new CurrentTenant();
        currentTenant.SetTenant(tenantId);

        var repo = new GenericRepository<Notification>(db);
        var uow = new UnitOfWork(db);
        var dispatcher = dispatcherMock?.Object ?? Mock.Of<INotificationDispatcher>();
        var webPush = Mock.Of<IWebPushService>();
        var userStoreMock = new Mock<IUserStore<AppUser>>();
        var userManager = new Mock<UserManager<AppUser>>(
            userStoreMock.Object, null!, null!, null!, null!, null!, null!, null!, null!).Object;

        return new NotificationService(repo, dispatcher, webPush, userManager, uow, currentTenant);
    }

    [Fact]
    public async Task SendToUserAsync_SetsUtcTimestampAndPreservesCreatedAt()
    {
        var dbName = Guid.NewGuid().ToString();
        var tenantId = Guid.NewGuid();
        await using var db = CreateDbContext(dbName, tenantId);
        var dispatcherMock = new Mock<INotificationDispatcher>();
        NotificationDto? dispatched = null;
        dispatcherMock
            .Setup(d => d.SendToUserAsync("user-1", It.IsAny<NotificationDto>(), It.IsAny<CancellationToken>()))
            .Callback<string, NotificationDto, CancellationToken>((_, dto, _) => dispatched = dto)
            .Returns(Task.CompletedTask);

        var service = CreateService(db, tenantId, dispatcherMock);

        var inputDto = new NotificationDto
        {
            Title = "Low Stock",
            Message = "Soda is low",
            Type = "warning",
            Link = "/products/1"
        };

        await service.SendToUserAsync("user-1", inputDto);

        var saved = await db.Notifications.SingleAsync();
        Assert.NotNull(dispatched);
        Assert.Equal(saved.Id, dispatched!.Id);
        Assert.Equal(tenantId, dispatched.TenantId);
        Assert.Equal("user-1", dispatched.UserId);
        Assert.Equal(DateTimeKind.Utc, dispatched.Timestamp.Kind);
        Assert.Equal(saved.CreatedAt, dispatched.Timestamp);
    }

    [Fact]
    public async Task GetUserNotificationsPagedAsync_PreservesOriginalCreatedAt_AndPaginatesDeterministically()
    {
        var dbName = Guid.NewGuid().ToString();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var baseTime = new DateTime(2026, 11, 15, 8, 30, 0, DateTimeKind.Unspecified);

        await using (var setupA = CreateDbContext(dbName, tenantA))
        {
            for (var i = 0; i < 45; i++)
            {
                setupA.Notifications.Add(new Notification
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantA,
                    UserId = "user-a1",
                    Title = $"Alert {i:D2}",
                    Message = i % 3 == 0 ? "Stock dropped" : "Sale completed",
                    Type = i % 3 == 0 ? "warning" : "info",
                    IsRead = i.IsEven(),
                    // Share timestamps in groups of 5 to verify deterministic ID tie-breaking
                    CreatedAt = DateTime.SpecifyKind(baseTime.AddHours(i / 5), DateTimeKind.Unspecified),
                });
            }

            // Same tenant, different user -> must never leak to user-a1
            setupA.Notifications.Add(new Notification
            {
                Id = Guid.NewGuid(),
                TenantId = tenantA,
                UserId = "user-a2",
                Title = "Secret User A2",
                Message = "Private alert",
                Type = "info",
                CreatedAt = DateTime.UtcNow,
            });
            await setupA.SaveChangesAsync();
        }

        await using (var setupB = CreateDbContext(dbName, tenantB))
        {
            setupB.Notifications.Add(new Notification
            {
                Id = Guid.NewGuid(),
                TenantId = tenantB,
                UserId = "user-a1",
                Title = "Secret Tenant B",
                Message = "Cross-tenant leak",
                Type = "warning",
                CreatedAt = DateTime.UtcNow,
            });
            await setupB.SaveChangesAsync();
        }

        await using var queryDb = CreateDbContext(dbName, tenantA);
        var service = CreateService(queryDb, tenantA);

        var p1 = await service.GetUserNotificationsPagedAsync("user-a1", page: 1, pageSize: 20);
        var p2 = await service.GetUserNotificationsPagedAsync("user-a1", page: 2, pageSize: 20);
        var p3 = await service.GetUserNotificationsPagedAsync("user-a1", page: 3, pageSize: 20);

        Assert.Equal(45, p1.TotalCount);
        Assert.Equal(20, p1.Items.Count);
        Assert.True(p1.HasNext);
        Assert.Equal(20, p2.Items.Count);
        Assert.True(p2.HasNext);
        Assert.Equal(5, p3.Items.Count);
        Assert.False(p3.HasNext);

        var allItems = p1.Items.Concat(p2.Items).Concat(p3.Items).ToList();
        Assert.Equal(45, allItems.Select(x => x.Id).Distinct().Count());
        Assert.DoesNotContain(allItems, x => x.Title.Contains("Secret"));

        // Every returned DTO preserves original CreatedAt (year 2026-11-15, NOT DateTime.UtcNow)
        // and explicitly carries DateTimeKind.Utc so JSON serialization appends 'Z'.
        Assert.All(allItems, item =>
        {
            Assert.Equal(DateTimeKind.Utc, item.Timestamp.Kind);
            Assert.Equal(2026, item.Timestamp.Year);
            Assert.Equal(11, item.Timestamp.Month);
            Assert.Equal(15, item.Timestamp.Day);
        });

        // Ordering check across page boundaries
        for (var i = 1; i < allItems.Count; i++)
        {
            Assert.True(allItems[i - 1].Timestamp >= allItems[i].Timestamp);
        }

        // Filtering checks
        var unreadOnly = await service.GetUserNotificationsPagedAsync("user-a1", page: 1, pageSize: 50, read: false);
        Assert.All(unreadOnly.Items, item => Assert.False(item.Read));
        Assert.Equal(22, unreadOnly.TotalCount);

        var warningSearch = await service.GetUserNotificationsPagedAsync("user-a1", page: 1, pageSize: 50, type: "warning", search: "dropped");
        Assert.Equal(15, warningSearch.TotalCount);
    }
}

internal static class IntTestExtensions
{
    public static bool IsEven(this int v) => v % 2 == 0;
}

