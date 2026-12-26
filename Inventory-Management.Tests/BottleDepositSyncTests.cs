using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Payment;
using Inventory_Management.Application.DTOs.Sale;
using Inventory_Management.Application.DTOs.SaleItem;
using Inventory_Management.Application.Features.BottleTypes.Commands;
using Inventory_Management.Application.Features.Products.Commands;
using Inventory_Management.Application.Features.Products.Queries;
using Inventory_Management.Application.Features.Sales.Commands;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Persistence.Repositories;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Inventory_Management.Tests;

public class BottleDepositSyncTests
{
    private sealed class TestCurrentTenant : ICurrentTenant
    {
        public Guid? TenantId { get; private set; }
        public void SetTenant(Guid tenantId) => TenantId = tenantId;
    }

    private sealed class TestUnitOfWork(AppDbContext db, Action? beforeSave = null) : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            beforeSave?.Invoke();
            return db.SaveChangesAsync(cancellationToken);
        }

        public async Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken cancellationToken = default)
        {
            await operation();
        }
    }

    private sealed class RollingBackTestUnitOfWork(AppDbContext db, Exception exceptionToThrow) : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
            => throw exceptionToThrow;

        public async Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken cancellationToken = default)
        {
            try
            {
                await operation();
            }
            catch
            {
                db.ChangeTracker.Clear();
                throw;
            }
        }
    }

    private sealed record SeedData(
        string DbName,
        Guid TenantId,
        Guid CategoryId,
        Guid CustomerId,
        Guid BottleTypeAId,
        Guid BottleTypeBId,
        Guid ProductA1Id,
        Guid ProductA2Id,
        Guid ProductB1Id,
        Guid ProductNonReturnableId,
        Guid ProductADeletedId);

    private static (AppDbContext Db, TestCurrentTenant Tenant, SeedData Seed) CreateSeededDb(string? dbName = null)
    {
        var name = dbName ?? $"BottleDepositSync_{Guid.NewGuid()}";
        var tid = Guid.NewGuid();
        var tenant = new TestCurrentTenant();
        tenant.SetTenant(tid);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            .Options;

        var db = new AppDbContext(options, tenant);
        var cat = new Category { Id = Guid.NewGuid(), TenantId = tid, Name = "Beverages", IsActive = true };
        var cust = new Customer { Id = Guid.NewGuid(), TenantId = tid, Name = "Kebede", Email = $"k-{tid:N}@t.et", PhoneNumber = "0911000001", Address = "AA" };

        var btA = new BottleType { Id = Guid.NewGuid(), TenantId = tid, Name = "Glass 330ml", Description = "Standard", DepositAmount = 20m, Capacity = "330ml", Material = "Glass", IsActive = true, UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        var btB = new BottleType { Id = Guid.NewGuid(), TenantId = tid, Name = "Glass 500ml", Description = "Large", DepositAmount = 15m, Capacity = "500ml", Material = "Glass", IsActive = true, UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };

        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var prodA1 = new Product
        {
            Id = Guid.NewGuid(), TenantId = tid, Name = "Beer A1", SKU = "BA1", Barcode = "1111111111111",
            Price = 100m, Cost = 60m, QuantityInStock = 50, CategoryId = cat.Id,
            IsReturnable = true, BottleTypeId = btA.Id, BottleDepositAmount = 20m, IsActive = true, UpdatedAt = baseTime
        };
        var prodA2 = new Product
        {
            Id = Guid.NewGuid(), TenantId = tid, Name = "Soda A2", SKU = "SA2", Barcode = "2222222222222",
            Price = 60m, Cost = 35m, QuantityInStock = 50, CategoryId = cat.Id,
            IsReturnable = true, BottleTypeId = btA.Id, BottleDepositAmount = 20m, IsActive = true, UpdatedAt = baseTime
        };
        var prodB1 = new Product
        {
            Id = Guid.NewGuid(), TenantId = tid, Name = "Juice B1", SKU = "JB1", Barcode = "3333333333333",
            Price = 80m, Cost = 45m, QuantityInStock = 40, CategoryId = cat.Id,
            IsReturnable = true, BottleTypeId = btB.Id, BottleDepositAmount = 15m, IsActive = true, UpdatedAt = baseTime
        };
        var prodN = new Product
        {
            Id = Guid.NewGuid(), TenantId = tid, Name = "Can Water", SKU = "CW1", Barcode = "4444444444444",
            Price = 25m, Cost = 10m, QuantityInStock = 100, CategoryId = cat.Id,
            IsReturnable = false, BottleTypeId = null, BottleDepositAmount = 0m, IsActive = true, UpdatedAt = baseTime
        };
        var prodADeleted = new Product
        {
            Id = Guid.NewGuid(), TenantId = tid, Name = "Old Beer", SKU = "OLD1",
            Price = 90m, Cost = 50m, QuantityInStock = 0, CategoryId = cat.Id,
            IsReturnable = true, BottleTypeId = btA.Id, BottleDepositAmount = 20m,
            IsActive = false, IsDeleted = true, DeletedAt = baseTime, UpdatedAt = baseTime
        };

        db.Tenants.Add(new Tenant { Id = tid, Name = "Shop", Code = $"S-{tid.ToString("N")[..6]}", IsActive = true, EnableBottleManagement = true });
        db.Categories.Add(cat);
        db.Customers.Add(cust);
        db.BottleTypes.AddRange(btA, btB);
        db.BottleInventories.AddRange(
            new BottleInventory { Id = Guid.NewGuid(), TenantId = tid, BottleTypeId = btA.Id, FullBottles = 100, EmptyBottles = 20 },
            new BottleInventory { Id = Guid.NewGuid(), TenantId = tid, BottleTypeId = btB.Id, FullBottles = 40, EmptyBottles = 10 });
        db.Products.AddRange(prodA1, prodA2, prodB1, prodN, prodADeleted);
        db.SaveChanges();

        return (db, tenant, new SeedData(name, tid, cat.Id, cust.Id, btA.Id, btB.Id, prodA1.Id, prodA2.Id, prodB1.Id, prodN.Id, prodADeleted.Id));
    }

    private static AppDbContext OpenFreshDb(string dbName, Guid tenantId)
    {
        var tenant = new TestCurrentTenant();
        tenant.SetTenant(tenantId);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new AppDbContext(options, tenant);
    }

    private static SaleService CreateSaleService(AppDbContext db, TestCurrentTenant tenant, IUnitOfWork uow)
    {
        var prodRepo = new GenericRepository<Product>(db);
        var variantRepo = new GenericRepository<ProductVariant>(db);
        var txRepo = new GenericRepository<InventoryTransaction>(db);
        var batchRepo = new GenericRepository<StockBatch>(db);
        var allocRepo = new GenericRepository<StockBatchAllocation>(db);
        var purItemRepo = new GenericRepository<PurchaseItem>(db);
        var tenantRepo = new GenericRepository<Tenant>(db);
        var btRepo = new GenericRepository<BottleType>(db);
        var bInvRepo = new GenericRepository<BottleInventory>(db);
        var bTxRepo = new GenericRepository<BottleTransaction>(db);
        var bBalRepo = new GenericRepository<CustomerBottleBalance>(db);
        var saleRepo = new SaleRepository(db);
        var custRepo = new GenericRepository<Customer>(db);
        var pvRepo = new GenericRepository<PaymentVerification>(db);
        var nsMock = new Mock<INotificationService>();
        var queueMock = new Mock<IBackgroundTaskQueue>();

        var bottleSync = new BottleInventorySyncService(bInvRepo, bTxRepo, bBalRepo, tenantRepo, tenant, prodRepo, uow);
        var invService = new InventoryService(prodRepo, txRepo, tenantRepo, tenant, uow, nsMock.Object, queueMock.Object, variantRepo, batchRepo, allocRepo, purItemRepo, bottleSync, bInvRepo);
        var saleBottleHandler = new ProcessSaleBottlesCommandHandler(prodRepo, bBalRepo, bottleSync, uow, tenant, nsMock.Object, queueMock.Object);

        var medMock = new Mock<IMediator>();
        medMock.Setup(m => m.Send(It.IsAny<ProcessSaleBottlesCommand>(), It.IsAny<CancellationToken>()))
            .Returns((ProcessSaleBottlesCommand cmd, CancellationToken ct) => saleBottleHandler.Handle(cmd, ct));

        return new SaleService(saleRepo, prodRepo, custRepo, pvRepo, invService, uow, nsMock.Object, queueMock.Object, tenant, medMock.Object, variantRepo, batchRepo, allocRepo, txRepo, bottleSync, btRepo);
    }

    [Fact]
    public async Task UpdateBottleType_UpdatesAllAssociatedProducts_LeavesOthersUnaffected_AndPersistsAcrossRestart()
    {
        var (db, tenant, s) = CreateSeededDb();
        await using (db)
        {
            var handler = new UpdateBottleTypeCommandHandler(
                new GenericRepository<BottleType>(db),
                new GenericRepository<BottleInventory>(db),
                new TestUnitOfWork(db),
                new GenericRepository<Product>(db));

            var ok = await handler.Handle(new UpdateBottleTypeCommand
            {
                Id = s.BottleTypeAId,
                Name = "Glass 330ml",
                Description = "Standard",
                DepositAmount = 35.504m, // Rounds to 35.50
                Capacity = "330ml",
                Material = "Glass",
                IsActive = true
            }, CancellationToken.None);

            Assert.True(ok);
        }

        // Open a brand new DbContext simulating backend restart
        await using var freshDb = OpenFreshDb(s.DbName, s.TenantId);
        var btA = await freshDb.BottleTypes.AsNoTracking().SingleAsync(x => x.Id == s.BottleTypeAId);
        var pA1 = await freshDb.Products.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == s.ProductA1Id);
        var pA2 = await freshDb.Products.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == s.ProductA2Id);
        var pB1 = await freshDb.Products.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == s.ProductB1Id);
        var pN = await freshDb.Products.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == s.ProductNonReturnableId);
        var pADel = await freshDb.Products.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == s.ProductADeletedId);

        Assert.Equal(35.50m, btA.DepositAmount);
        Assert.Equal(35.50m, pA1.BottleDepositAmount);
        Assert.Equal(35.50m, pA2.BottleDepositAmount);
        Assert.Equal(15m, pB1.BottleDepositAmount);
        Assert.Equal(0m, pN.BottleDepositAmount);
        Assert.Equal(20m, pADel.BottleDepositAmount); // Soft-deleted product untouched
        Assert.True(pA1.UpdatedAt > new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), pB1.UpdatedAt);
    }

    [Fact]
    public async Task UpdateBottleType_SkipsNoOpUpdates_AndSelfHealsOnlyDriftedProducts()
    {
        var (db, _, s) = CreateSeededDb();
        await using var _ = db;
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var saveCount = 0;

        var handler = new UpdateBottleTypeCommandHandler(
            new GenericRepository<BottleType>(db),
            new GenericRepository<BottleInventory>(db),
            new TestUnitOfWork(db, () => saveCount++),
            new GenericRepository<Product>(db));

        // 1. Re-saving exact same values when everything is already synced performs 0 DB saves
        var ok = await handler.Handle(new UpdateBottleTypeCommand
        {
            Id = s.BottleTypeAId,
            Name = "Glass 330ml",
            Description = "Standard",
            DepositAmount = 20m,
            Capacity = "330ml",
            Material = "Glass",
            IsActive = true
        }, CancellationToken.None);

        Assert.True(ok);
        Assert.Equal(0, saveCount);
        Assert.Equal(baseTime, (await db.BottleTypes.AsNoTracking().SingleAsync(x => x.Id == s.BottleTypeAId)).UpdatedAt);
        Assert.Equal(baseTime, (await db.Products.AsNoTracking().SingleAsync(x => x.Id == s.ProductA1Id)).UpdatedAt);

        // 2. Drift only Product A2, re-save same deposit 20m -> only Product A2 is updated
        var drifted = await db.Products.SingleAsync(x => x.Id == s.ProductA2Id);
        drifted.BottleDepositAmount = 12m;
        drifted.UpdatedAt = baseTime;
        await db.SaveChangesAsync();
        saveCount = 0;

        await handler.Handle(new UpdateBottleTypeCommand
        {
            Id = s.BottleTypeAId,
            Name = "Glass 330ml",
            Description = "Standard",
            DepositAmount = 20m,
            Capacity = "330ml",
            Material = "Glass",
            IsActive = true
        }, CancellationToken.None);

        Assert.Equal(1, saveCount);
        Assert.Equal(20m, (await db.Products.AsNoTracking().SingleAsync(x => x.Id == s.ProductA2Id)).BottleDepositAmount);
        Assert.True((await db.Products.AsNoTracking().SingleAsync(x => x.Id == s.ProductA2Id)).UpdatedAt > baseTime);
        Assert.Equal(baseTime, (await db.Products.AsNoTracking().SingleAsync(x => x.Id == s.ProductA1Id)).UpdatedAt);
        Assert.Equal(baseTime, (await db.BottleTypes.AsNoTracking().SingleAsync(x => x.Id == s.BottleTypeAId)).UpdatedAt);
    }

    [Fact]
    public async Task UpdateBottleType_FailedUpdate_RollsBackWithoutInconsistentState_AndPreservesNonDuplicateError()
    {
        var (db, _, s) = CreateSeededDb();
        await using (db)
        {
            // Duplicate name failure leaves bottle type and products intact
            var dupHandler = new UpdateBottleTypeCommandHandler(
                new GenericRepository<BottleType>(db),
                new GenericRepository<BottleInventory>(db),
                new TestUnitOfWork(db),
                new GenericRepository<Product>(db));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                dupHandler.Handle(new UpdateBottleTypeCommand
                {
                    Id = s.BottleTypeAId,
                    Name = "Glass 500ml", // Conflicts with BottleType B
                    DepositAmount = 99m,
                    IsActive = true
                }, CancellationToken.None));

            // Real non-duplicate DbUpdateException is rethrown (not masked as duplicate name)
            var dbFailHandler = new UpdateBottleTypeCommandHandler(
                new GenericRepository<BottleType>(db),
                new GenericRepository<BottleInventory>(db),
                new RollingBackTestUnitOfWork(db, new DbUpdateException("Simulated disk write failure")),
                new GenericRepository<Product>(db));

            var ex = await Assert.ThrowsAsync<DbUpdateException>(() =>
                dbFailHandler.Handle(new UpdateBottleTypeCommand
                {
                    Id = s.BottleTypeAId,
                    Name = "Glass 330ml Renamed",
                    DepositAmount = 88m,
                    IsActive = true
                }, CancellationToken.None));
            Assert.Contains("Simulated disk write failure", ex.Message);
        }

        await using var freshDb = OpenFreshDb(s.DbName, s.TenantId);
        Assert.Equal(20m, (await freshDb.BottleTypes.AsNoTracking().SingleAsync(x => x.Id == s.BottleTypeAId)).DepositAmount);
        Assert.Equal(20m, (await freshDb.Products.AsNoTracking().SingleAsync(x => x.Id == s.ProductA1Id)).BottleDepositAmount);
        Assert.Equal(20m, (await freshDb.Products.AsNoTracking().SingleAsync(x => x.Id == s.ProductA2Id)).BottleDepositAmount);
    }

    [Fact]
    public async Task ProductQueries_AlwaysReflectLiveBottleTypeDeposit_EvenIfProductColumnDrifted()
    {
        var (db, tenant, s) = CreateSeededDb();
        await using var _ = db;

        // Simulate stale pre-fix product column values while BottleType has the authoritative value
        var btA = await db.BottleTypes.SingleAsync(x => x.Id == s.BottleTypeAId);
        btA.DepositAmount = 42.75m;
        var pA1 = await db.Products.SingleAsync(x => x.Id == s.ProductA1Id);
        pA1.BottleDepositAmount = 10m;
        await db.SaveChangesAsync();

        var prodRepo = new GenericRepository<Product>(db);
        var all = (await new GetAllProductsQueryHandler(prodRepo, null, tenant).Handle(new GetAllProductsQuery(), default)).ToList();
        var paged = await new GetPagedProductsQueryHandler(prodRepo, null, null, null, tenant).Handle(new GetPagedProductsQuery(new PagedRequest { Page = 1, PageSize = 20 }), default);
        var byId = await new GetProductByIdQueryHandler(prodRepo, null, null, null, null, tenant).Handle(new GetProductByIdQuery(s.ProductA1Id), default);
        var byBarcode = await new GetProductByBarcodeQueryHandler(prodRepo, null, null, tenant).Handle(new GetProductByBarcodeQuery("1111111111111"), default);

        Assert.Equal(42.75m, all.Single(p => p.Id == s.ProductA1Id).BottleDepositAmount);
        Assert.Equal(42.75m, paged.Items.Single(p => p.Id == s.ProductA1Id).BottleDepositAmount);
        Assert.Equal(42.75m, byId.BottleDepositAmount);
        Assert.Equal(42.75m, byBarcode.BottleDepositAmount);
        Assert.Equal(15m, all.Single(p => p.Id == s.ProductB1Id).BottleDepositAmount);
        Assert.Equal(0m, all.Single(p => p.Id == s.ProductNonReturnableId).BottleDepositAmount);
    }

    [Fact]
    public async Task SaleUsesUpdatedDeposit_AndZeroDeposit_WhileHistoricalSalesAndReturnsRetainOriginalDeposit()
    {
        var (db, tenant, s) = CreateSeededDb();
        await using var _ = db;

        var uow = new TestUnitOfWork(db);
        var saleService = CreateSaleService(db, tenant, uow);
        var updateBt = new UpdateBottleTypeCommandHandler(
            new GenericRepository<BottleType>(db),
            new GenericRepository<BottleInventory>(db),
            uow,
            new GenericRepository<Product>(db));

        // Sale 1 at original deposit 20m (qty 2 => 40m deposit)
        var sale1 = await saleService.CreateSaleAsync(new CreateSaleDto
        {
            CustomerId = s.CustomerId,
            PaymentMethod = "Cash",
            AmountReceived = 300m,
            Items = [new CreateSaleItemDto { ProductId = s.ProductA1Id, Quantity = 2, UnitPrice = 100m, IsBottleExchange = false, BottleDepositAmount = 20m }]
        }, "cashier-1", "Cashier");

        Assert.Equal(40m, sale1.TotalBottleDeposit);
        Assert.Equal(20m, sale1.Items[0].BottleDepositAmount);

        // Update bottle deposit from 20 -> 35
        await updateBt.Handle(new UpdateBottleTypeCommand
        {
            Id = s.BottleTypeAId, Name = "Glass 330ml", Description = "Standard", DepositAmount = 35m,
            Capacity = "330ml", Material = "Glass", IsActive = true
        }, default);

        // Sale 2 sends STALE client deposit 20m -> backend must charge updated 35m!
        var sale2 = await saleService.CreateSaleAsync(new CreateSaleDto
        {
            CustomerId = s.CustomerId,
            PaymentMethod = "Cash",
            AmountReceived = 200m,
            Items = [new CreateSaleItemDto { ProductId = s.ProductA2Id, Quantity = 1, UnitPrice = 60m, IsBottleExchange = false, BottleDepositAmount = 20m }]
        }, "cashier-1", "Cashier");

        Assert.Equal(35m, sale2.TotalBottleDeposit);
        Assert.Equal(35m, sale2.Items[0].BottleDepositAmount);

        // Customer deposit balance is 40 + 35 = 75
        var bal = await db.CustomerBottleBalances.SingleAsync(x => x.CustomerId == s.CustomerId && x.BottleTypeId == s.BottleTypeAId);
        Assert.Equal(3, bal.Balance);
        Assert.Equal(75m, bal.TotalDeposit);

        // Update bottle deposit from 35 -> 0
        await updateBt.Handle(new UpdateBottleTypeCommand
        {
            Id = s.BottleTypeAId, Name = "Glass 330ml", Description = "Standard", DepositAmount = 0m,
            Capacity = "330ml", Material = "Glass", IsActive = true
        }, default);

        Assert.Equal(0m, (await db.Products.AsNoTracking().SingleAsync(x => x.Id == s.ProductA1Id)).BottleDepositAmount);

        // Sale 3 sends STALE client deposit 35m -> backend must charge 0m (NOT fall back to stale 35m!)
        var sale3 = await saleService.CreateSaleAsync(new CreateSaleDto
        {
            CustomerId = s.CustomerId,
            PaymentMethod = "Cash",
            AmountReceived = 100m,
            Items = [new CreateSaleItemDto { ProductId = s.ProductA1Id, Quantity = 1, UnitPrice = 100m, IsBottleExchange = false, BottleDepositAmount = 35m }]
        }, "cashier-1", "Cashier");

        Assert.Equal(0m, sale3.TotalBottleDeposit);
        Assert.Equal(0m, sale3.Items[0].BottleDepositAmount);

        // Historical Sale 1 and Sale 2 are completely unchanged
        var storedSale1 = await saleService.GetByIdAsync(sale1.Id);
        var storedSale2 = await saleService.GetByIdAsync(sale2.Id);
        Assert.Equal(40m, storedSale1.TotalBottleDeposit);
        Assert.Equal(20m, storedSale1.Items[0].BottleDepositAmount);
        Assert.Equal(35m, storedSale2.TotalBottleDeposit);
        Assert.Equal(35m, storedSale2.Items[0].BottleDepositAmount);

        // Returning 1 item from historical Sale 1 refunds its ORIGINAL 20m deposit (75 -> 55)
        await saleService.ReturnItemsAsync(sale1.Id, new SaleReturnRequestDto
        {
            Items = [new SaleReturnLineDto { SaleItemId = sale1.Items[0].Id, Quantity = 1 }]
        }, "admin-1", "Admin");

        bal = await db.CustomerBottleBalances.AsNoTracking().SingleAsync(x => x.CustomerId == s.CustomerId && x.BottleTypeId == s.BottleTypeAId);
        Assert.Equal(3, bal.Balance); // 4 issued - 1 returned
        Assert.Equal(55m, bal.TotalDeposit);
    }

    [Fact]
    public async Task PaymentVerification_UsesAuthoritativeBottleTypeDeposit_OverStaleClientAmount()
    {
        var (db, tenant, s) = CreateSeededDb();
        await using var _ = db;

        var dest = new PaymentDestination
        {
            Id = Guid.NewGuid(), TenantId = s.TenantId, Name = "CBE Main",
            Type = PaymentDestinationType.BankAccount, BankCode = "cbe", BankName = "CBE",
            AccountNumber = "1000123456", IsActive = true
        };
        db.PaymentDestinations.Add(dest);
        var btA = await db.BottleTypes.SingleAsync(x => x.Id == s.BottleTypeAId);
        btA.DepositAmount = 35m;
        await db.SaveChangesAsync();

        var chekiMock = new Mock<IChekiVerificationService>();
        chekiMock.Setup(c => c.VerifyPaymentAsync(It.IsAny<ChekiVerifyRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChekiVerifyResponse
            {
                Success = true,
                Verified = true,
                BankCode = "cbe",
                Reference = "FT2612260001",
                Amount = 270m,
                Currency = "ETB",
                ReceiverAccount = "1000123456"
            });

        var prodRepo = new GenericRepository<Product>(db);
        var bInvRepo = new GenericRepository<BottleInventory>(db);
        var bTxRepo = new GenericRepository<BottleTransaction>(db);
        var bBalRepo = new GenericRepository<CustomerBottleBalance>(db);
        var tenantRepo = new GenericRepository<Tenant>(db);
        var uow = new TestUnitOfWork(db);
        var bottleSync = new BottleInventorySyncService(bInvRepo, bTxRepo, bBalRepo, tenantRepo, tenant, prodRepo, uow);

        var service = new PaymentVerificationService(
            new GenericRepository<PaymentVerification>(db),
            new GenericRepository<PaymentDestination>(db),
            new SaleRepository(db),
            prodRepo,
            uow,
            chekiMock.Object,
            NullLogger<PaymentVerificationService>.Instance,
            currentTenant: tenant,
            variantRepository: new GenericRepository<ProductVariant>(db),
            bottleTypeRepository: new GenericRepository<BottleType>(db),
            bottleSyncService: bottleSync);

        var res = await service.VerifyCustomerPaymentAsync(new VerifyPaymentRequestDto
        {
            PaymentDestinationId = dest.Id,
            BankCode = "cbe",
            SubmittedReference = "FT2612260001",
            Cart = new CreateSaleDto
            {
                Items =
                [
                    new CreateSaleItemDto
                    {
                        ProductId = s.ProductA1Id,
                        Quantity = 2,
                        UnitPrice = 100m,
                        IsBottleExchange = false,
                        BottleDepositAmount = 20m // Stale client deposit!
                    }
                ]
            }
        }, "u1", "Cashier");

        // Expected amount must be 2*100 + 2*35 = 270 (not 240)
        Assert.Equal(270m, res.ExpectedAmount);
    }

    [Fact]
    public async Task MultiTenant_UpdateBottleType_DoesNotAffectOtherTenantProducts()
    {
        var (db1, tenant1, s1) = CreateSeededDb();
        var t2 = Guid.NewGuid();
        var cat2 = new Category { Id = Guid.NewGuid(), TenantId = t2, Name = "Drinks 2", IsActive = true };
        var bt2 = new BottleType { Id = Guid.NewGuid(), TenantId = t2, Name = "Glass 330ml", DepositAmount = 18m, IsActive = true };
        var p2 = new Product
        {
            Id = Guid.NewGuid(), TenantId = t2, Name = "T2 Drink", SKU = "T2D", Price = 50m, Cost = 30m,
            QuantityInStock = 10, CategoryId = cat2.Id, IsReturnable = true, BottleTypeId = bt2.Id, BottleDepositAmount = 18m, IsActive = true
        };

        await using (var db2Seed = OpenFreshDb(s1.DbName, t2))
        {
            db2Seed.Tenants.Add(new Tenant { Id = t2, Name = "Tenant 2", Code = "T2", IsActive = true, EnableBottleManagement = true });
            db2Seed.Categories.Add(cat2);
            db2Seed.BottleTypes.Add(bt2);
            db2Seed.Products.Add(p2);
            await db2Seed.SaveChangesAsync();
        }

        await using (db1)
        {
            var handler = new UpdateBottleTypeCommandHandler(
                new GenericRepository<BottleType>(db1),
                new GenericRepository<BottleInventory>(db1),
                new TestUnitOfWork(db1),
                new GenericRepository<Product>(db1));

            await handler.Handle(new UpdateBottleTypeCommand
            {
                Id = s1.BottleTypeAId, Name = "Glass 330ml", Description = "Standard",
                DepositAmount = 50m, Capacity = "330ml", Material = "Glass", IsActive = true
            }, default);
        }

        await using var verify2 = OpenFreshDb(s1.DbName, t2);
        Assert.Equal(18m, (await verify2.BottleTypes.AsNoTracking().SingleAsync(x => x.Id == bt2.Id)).DepositAmount);
        Assert.Equal(18m, (await verify2.Products.AsNoTracking().SingleAsync(x => x.Id == p2.Id)).BottleDepositAmount);
    }
}

