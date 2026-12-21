using Inventory_Management.Application.Features.BottleTypes.Commands;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Inventory_Management.Tests;

public class DuplicatePreventionTests
{
    private sealed class TestTenant(Guid id) : ICurrentTenant
    {
        public Guid? TenantId => id;
        public void SetTenant(Guid tenantId) { }
    }

    private sealed class TestUnitOfWork(AppDbContext db) : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
            => db.SaveChangesAsync(cancellationToken);

        public Task ExecuteInTransactionAsync(Func<Task> action, CancellationToken cancellationToken = default)
            => action();
    }

    [Fact]
    public async Task BottleType_RejectsCaseInsensitiveDuplicateNameWithinSameTenant_AllowsOtherTenant()
    {
        var dbName = nameof(BottleType_RejectsCaseInsensitiveDuplicateNameWithinSameTenant_AllowsOtherTenant);
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        await using var dbA = new AppDbContext(options, new TestTenant(tenantA));
        var createA = new CreateBottleTypeCommandHandler(
            new GenericRepository<BottleType>(dbA),
            new GenericRepository<BottleInventory>(dbA),
            new TestUnitOfWork(dbA));
        var updateA = new UpdateBottleTypeCommandHandler(
            new GenericRepository<BottleType>(dbA),
            new GenericRepository<BottleInventory>(dbA),
            new TestUnitOfWork(dbA));

        var id1 = await createA.Handle(new CreateBottleTypeCommand { Name = "330ml Glass", DepositAmount = 10m }, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            createA.Handle(new CreateBottleTypeCommand { Name = "  330ml glass  ", DepositAmount = 10m }, default));

        var id2 = await createA.Handle(new CreateBottleTypeCommand { Name = "500ml Glass", DepositAmount = 15m }, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            updateA.Handle(new UpdateBottleTypeCommand { Id = id2, Name = "330ML GLASS", DepositAmount = 15m, IsActive = true }, default));
        Assert.NotEqual(id1, id2);

        // Tenant B may independently create the same bottle type name
        await using var dbB = new AppDbContext(options, new TestTenant(tenantB));
        var createB = new CreateBottleTypeCommandHandler(
            new GenericRepository<BottleType>(dbB),
            new GenericRepository<BottleInventory>(dbB),
            new TestUnitOfWork(dbB));
        var idB = await createB.Handle(new CreateBottleTypeCommand { Name = "330ml Glass", DepositAmount = 12m }, default);
        Assert.NotEqual(Guid.Empty, idB);
    }
}

