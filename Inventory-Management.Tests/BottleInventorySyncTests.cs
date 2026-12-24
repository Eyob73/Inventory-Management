using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Inventory;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.DTOs.Purchase;
using Inventory_Management.Application.DTOs.Sale;
using Inventory_Management.Application.DTOs.SaleItem;
using Inventory_Management.Application.Features.BottleInventory.Commands;
using Inventory_Management.Application.Features.BottleInventory.Queries;
using Inventory_Management.Application.Features.BottleReports.Queries;
using Inventory_Management.Application.Features.BottleTransactions.Queries;
using Inventory_Management.Application.Features.BottleTypes.Commands;
using Inventory_Management.Application.Features.CustomerBottles.Commands;
using Inventory_Management.Application.Features.Products.Commands;
using Inventory_Management.Application.Features.Sales.Commands;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Persistence.Repositories;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Inventory_Management.Tests;

public class BottleInventorySyncTests
{
    private sealed class TestCurrentTenant : ICurrentTenant
    {
        public Guid? TenantId { get; private set; }
        public void SetTenant(Guid tenantId) => TenantId = tenantId;
    }

    private sealed class TestUnitOfWork(AppDbContext db) : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => db.SaveChangesAsync(cancellationToken);
        public async Task ExecuteInTransactionAsync(Func<Task> action, CancellationToken cancellationToken = default) => await action();
        public void Dispose() { }
    }

    private sealed record Fixture(
        AppDbContext Db,
        TestCurrentTenant Tenant,
        Guid TenantId,
        Guid BottleTypeId,
        Guid CategoryId,
        Guid CustomerId,
        Guid ProductId,
        BottleInventorySyncService BottleSync,
        InventoryService Inventory,
        PurchaseService Purchases,
        SaleService Sales,
        AdjustBottleInventoryCommandHandler AdjustEmpty,
        AddFullBottlesCommandHandler AddFull,
        DecreaseFullBottlesCommandHandler DecreaseFull,
        ReturnBottleCommandHandler ReturnBottle,
        CreateProductCommandHandler CreateProduct,
        UpdateBottleTypeCommandHandler UpdateBottleType,
        GetBottleInventoryQueryHandler GetBottleInventory,
        GetBottleDashboardStatsQueryHandler GetStats,
        GetBottleTransactionsQueryHandler GetTransactions);

    private static Fixture CreateFixture(int initialFull = 100, int initialEmpty = 40, bool enableBottles = true, string? dbName = null)
    {
        var tid = Guid.NewGuid();
        var tenant = new TestCurrentTenant();
        tenant.SetTenant(tid);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName ?? $"BottleSync_{Guid.NewGuid()}")
            .Options;

        var db = new AppDbContext(options, tenant);
        var uow = new TestUnitOfWork(db);

        db.Tenants.Add(new Tenant
        {
            Id = tid,
            Name = "Beverage Shop",
            Code = $"BV-{tid.ToString("N")[..6]}",
            IsActive = true,
            EnableBottleManagement = enableBottles
        });

        var cat = new Category { Id = Guid.NewGuid(), TenantId = tid, Name = "Drinks", IsActive = true };
        var sup = new Supplier { Id = Guid.NewGuid(), TenantId = tid, Name = "Bottler", ContactName = "X", Email = $"b-{tid:N}@t.et", PhoneNumber = "0911000000", Address = "AA", IsActive = true };
        var cust = new Customer { Id = Guid.NewGuid(), TenantId = tid, Name = "Abebe", Email = $"c-{tid:N}@t.et", PhoneNumber = "0911000001", Address = "AA" };
        var bt = new BottleType { Id = Guid.NewGuid(), TenantId = tid, Name = "Glass 330ml", DepositAmount = 20m, Capacity = "330ml", Material = "Glass", IsActive = true };
        var inv = new BottleInventory { Id = Guid.NewGuid(), TenantId = tid, BottleTypeId = bt.Id, FullBottles = initialFull, EmptyBottles = initialEmpty };
        var prod = new Product
        {
            Id = Guid.NewGuid(),
            TenantId = tid,
            Name = "Beer 330ml",
            SKU = "BEER-330",
            Price = 80m,
            Cost = 50m,
            QuantityInStock = initialFull,
            CategoryId = cat.Id,
            SupplierId = sup.Id,
            IsReturnable = true,
            BottleTypeId = bt.Id,
            BottleDepositAmount = 20m,
            IsActive = true
        };

        db.Categories.Add(cat);
        db.Suppliers.Add(sup);
        db.Customers.Add(cust);
        db.BottleTypes.Add(bt);
        db.BottleInventories.Add(inv);
        db.Products.Add(prod);
        db.SaveChanges();

        var prodRepo = new GenericRepository<Product>(db);
        var variantRepo = new GenericRepository<ProductVariant>(db);
        var txRepo = new GenericRepository<InventoryTransaction>(db);
        var batchRepo = new GenericRepository<StockBatch>(db);
        var allocRepo = new GenericRepository<StockBatchAllocation>(db);
        var tenantRepo = new GenericRepository<Tenant>(db);
        var btRepo = new GenericRepository<BottleType>(db);
        var bInvRepo = new GenericRepository<BottleInventory>(db);
        var bTxRepo = new GenericRepository<BottleTransaction>(db);
        var bBalRepo = new GenericRepository<CustomerBottleBalance>(db);
        var purRepo = new PurchaseRepository(db);
        var purItemRepo = new GenericRepository<PurchaseItem>(db);
        var supRepo = new GenericRepository<Supplier>(db);
        var saleRepo = new SaleRepository(db);
        var custRepo = new GenericRepository<Customer>(db);
        var pvRepo = new GenericRepository<PaymentVerification>(db);

        var nsMock = new Mock<INotificationService>();
        var queueMock = new Mock<IBackgroundTaskQueue>();
        var storageMock = new Mock<IFileStorageService>();

        var bottleSync = new BottleInventorySyncService(bInvRepo, bTxRepo, bBalRepo, tenantRepo, tenant, prodRepo, uow);
        var inventoryService = new InventoryService(
            prodRepo, txRepo, tenantRepo, tenant, uow, nsMock.Object, queueMock.Object,
            variantRepo, batchRepo, allocRepo, purItemRepo, bottleSync, bInvRepo);

        var purchaseService = new PurchaseService(
            purRepo, purItemRepo, supRepo, prodRepo, inventoryService, uow, nsMock.Object,
            bInvRepo, bTxRepo, tenant, tenantRepo, queueMock.Object, variantRepo, batchRepo, allocRepo, bottleSync);

        var saleBottleHandler = new ProcessSaleBottlesCommandHandler(
            prodRepo, bBalRepo, bottleSync, uow, tenant, nsMock.Object, queueMock.Object);

        var medMock = new Mock<IMediator>();
        medMock.Setup(m => m.Send(It.IsAny<ProcessSaleBottlesCommand>(), It.IsAny<CancellationToken>()))
            .Returns((ProcessSaleBottlesCommand cmd, CancellationToken ct) => saleBottleHandler.Handle(cmd, ct));

        var saleService = new SaleService(
            saleRepo, prodRepo, custRepo, pvRepo, inventoryService, uow, nsMock.Object,
            queueMock.Object, tenant, medMock.Object, variantRepo, batchRepo, allocRepo, txRepo, bottleSync);

        var adjustEmpty = new AdjustBottleInventoryCommandHandler(bottleSync, uow, nsMock.Object, queueMock.Object, tenant);
        var addFull = new AddFullBottlesCommandHandler(bottleSync, bInvRepo, prodRepo, uow, nsMock.Object, queueMock.Object, tenant);
        var decreaseFull = new DecreaseFullBottlesCommandHandler(bottleSync, bInvRepo, prodRepo, uow, nsMock.Object, queueMock.Object, tenant);
        var returnBottle = new ReturnBottleCommandHandler(bottleSync, bBalRepo, uow, nsMock.Object, queueMock.Object, tenant);
        var createProduct = new CreateProductCommandHandler(
            prodRepo, btRepo, uow, storageMock.Object, nsMock.Object,
            new GenericRepository<Category>(db), supRepo, queueMock.Object, tenant,
            null, variantRepo, txRepo, batchRepo, bottleSync);
        var updateBt = new UpdateBottleTypeCommandHandler(btRepo, bInvRepo, uow);
        var getInv = new GetBottleInventoryQueryHandler(bInvRepo, prodRepo);
        var getStats = new GetBottleDashboardStatsQueryHandler(bInvRepo, bBalRepo, btRepo);
        var getTxs = new GetBottleTransactionsQueryHandler(bTxRepo, prodRepo, tenant);

        return new Fixture(
            db, tenant, tid, bt.Id, cat.Id, cust.Id, prod.Id, bottleSync,
            inventoryService, purchaseService, saleService, adjustEmpty, addFull, decreaseFull, returnBottle,
            createProduct, updateBt, getInv, getStats, getTxs);
    }

    [Fact]
    public async Task StockAddition_IncreasesFullOnly_AndRecordsBalances()
    {
        var f = CreateFixture(initialFull: 100, initialEmpty: 40);

        await f.Inventory.AdjustStockAsync(f.ProductId, null, 20, "Manual stock in", "admin-1", 55m, idempotencyKey: "adj-add-1");

        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(120, inv.FullBottles);
        Assert.Equal(40, inv.EmptyBottles);

        var btx = await f.Db.BottleTransactions.SingleAsync();
        Assert.Equal(20, btx.Quantity);
        Assert.Equal(100, btx.PreviousFullBottles);
        Assert.Equal(120, btx.NewFullBottles);
        Assert.Equal(40, btx.PreviousEmptyBottles);
        Assert.Equal(40, btx.NewEmptyBottles);
        Assert.Equal("admin-1", btx.CreatedBy);
    }

    [Fact]
    public async Task StockRemoval_DecreasesFull_IncreasesEmptyProportionally()
    {
        var f = CreateFixture(initialFull: 100, initialEmpty: 40);

        await f.Inventory.AdjustStockAsync(f.ProductId, null, -15, "Removed bottles", "admin-1", null, idempotencyKey: "adj-rem-1");

        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(85, inv.FullBottles);
        Assert.Equal(55, inv.EmptyBottles);

        var btx = await f.Db.BottleTransactions.SingleAsync();
        Assert.Equal(-15, btx.Quantity);
        Assert.Equal(100, btx.PreviousFullBottles);
        Assert.Equal(85, btx.NewFullBottles);
        Assert.Equal(40, btx.PreviousEmptyBottles);
        Assert.Equal(55, btx.NewEmptyBottles);
    }

    [Fact]
    public async Task StockRemoval_MoreThanFullBottles_Throws_AndDoesNotModifyBottles()
    {
        var f = CreateFixture(initialFull: 10, initialEmpty: 40);
        var prod = await f.Db.Products.FindAsync(f.ProductId);
        prod!.QuantityInStock = 50; // Simulate historical drift where product stock exceeds bottle full count
        await f.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.Inventory.AdjustStockAsync(f.ProductId, null, -15, "Over remove", "admin-1"));

        var inv = await f.Db.BottleInventories.AsNoTracking().SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(10, inv.FullBottles);
        Assert.Equal(40, inv.EmptyBottles);
        Assert.Empty(await f.Db.BottleTransactions.ToListAsync());
    }

    [Fact]
    public async Task DuplicateIdempotencyKey_DoesNotDoubleApplyBottleAdjustment()
    {
        var f = CreateFixture(initialFull: 100, initialEmpty: 40);

        await f.Inventory.AdjustStockAsync(f.ProductId, null, 20, "First", "admin-1", 50m, idempotencyKey: "dup-key-1");
        await f.Inventory.AdjustStockAsync(f.ProductId, null, 20, "Retry", "admin-1", 50m, idempotencyKey: "dup-key-1");

        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(120, inv.FullBottles);
        Assert.Equal(40, inv.EmptyBottles);
        Assert.Single(await f.Db.BottleTransactions.ToListAsync());

        // Also verify empty-bottle adjust idempotency
        await f.AdjustEmpty.Handle(new AdjustBottleInventoryCommand
        {
            BottleTypeId = f.BottleTypeId,
            AdjustmentType = BottleAdjustmentType.Damaged,
            Quantity = 5,
            Reason = "Broken crate",
            User = "admin-1",
            IdempotencyKey = "empty-dup-1"
        }, CancellationToken.None);
        await f.AdjustEmpty.Handle(new AdjustBottleInventoryCommand
        {
            BottleTypeId = f.BottleTypeId,
            AdjustmentType = BottleAdjustmentType.Damaged,
            Quantity = 5,
            Reason = "Broken crate retry",
            User = "admin-1",
            IdempotencyKey = "empty-dup-1"
        }, CancellationToken.None);

        inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(35, inv.EmptyBottles);
        Assert.Equal(5, inv.DamagedBottles);
    }

    [Fact]
    public async Task EmptyBottleAdjust_RejectsNegativeAndOverRemoval()
    {
        var f = CreateFixture(initialFull: 100, initialEmpty: 10);

        await Assert.ThrowsAsync<ArgumentException>(() => f.AdjustEmpty.Handle(new AdjustBottleInventoryCommand
        {
            BottleTypeId = f.BottleTypeId,
            AdjustmentType = BottleAdjustmentType.Damaged,
            Quantity = -3,
            Reason = "Invalid negative",
            User = "admin-1"
        }, CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => f.AdjustEmpty.Handle(new AdjustBottleInventoryCommand
        {
            BottleTypeId = f.BottleTypeId,
            AdjustmentType = BottleAdjustmentType.Lost,
            Quantity = 15,
            Reason = "More than empty",
            User = "admin-1"
        }, CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => f.AdjustEmpty.Handle(new AdjustBottleInventoryCommand
        {
            BottleTypeId = f.BottleTypeId,
            AdjustmentType = BottleAdjustmentType.Correction,
            Quantity = -11,
            Reason = "Would go negative",
            User = "admin-1"
        }, CancellationToken.None));

        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(10, inv.EmptyBottles);
        Assert.Equal(0, inv.DamagedBottles);
        Assert.Equal(0, inv.LostBottles);
    }

    [Fact]
    public async Task UpdateBottleType_DoesNotOverwriteEmptyBottles()
    {
        var f = CreateFixture(initialFull: 100, initialEmpty: 40);

        var ok = await f.UpdateBottleType.Handle(new UpdateBottleTypeCommand
        {
            Id = f.BottleTypeId,
            Name = "Glass 330ml Updated",
            Description = "Updated desc",
            DepositAmount = 25m,
            Capacity = "330ml",
            Material = "Glass",
            IsActive = true,
            Quantity = 0 // Must NOT overwrite EmptyBottles
        }, CancellationToken.None);

        Assert.True(ok);
        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(40, inv.EmptyBottles);
    }

    [Fact]
    public async Task Sale_And_CancelSale_SynchronizeAndReverseBottles()
    {
        var f = CreateFixture(initialFull: 50, initialEmpty: 10);

        var sale = await f.Sales.CreateSaleAsync(new CreateSaleDto
        {
            CustomerId = f.CustomerId,
            PaymentMethod = "Cash",
            AmountReceived = 1000m,
            Items =
            [
                new CreateSaleItemDto
                {
                    ProductId = f.ProductId,
                    Quantity = 6,
                    UnitPrice = 80m,
                    IsBottleExchange = false,
                    BottleDepositAmount = 20m
                }
            ]
        }, "cashier-1", "Cashier One");

        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        var bal = await f.Db.CustomerBottleBalances.SingleAsync(x => x.CustomerId == f.CustomerId);
        Assert.Equal(44, inv.FullBottles);
        Assert.Equal(10, inv.EmptyBottles);
        Assert.Equal(6, inv.WithCustomers);
        Assert.Equal(6, bal.Balance);
        Assert.Equal(120m, bal.TotalDeposit);

        await f.Sales.CancelSaleAsync(sale.Id, "admin-1", "Admin");

        inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        bal = await f.Db.CustomerBottleBalances.SingleAsync(x => x.CustomerId == f.CustomerId);
        Assert.Equal(50, inv.FullBottles);
        Assert.Equal(10, inv.EmptyBottles);
        Assert.Equal(0, inv.WithCustomers);
        Assert.Equal(0, bal.Balance);
        Assert.Equal(0m, bal.TotalDeposit);
    }

    [Fact]
    public async Task ReturnBottle_RejectsExcessRefund_AndUpdatesBalancesAtomically()
    {
        var f = CreateFixture(initialFull: 50, initialEmpty: 10);
        f.Db.CustomerBottleBalances.Add(new CustomerBottleBalance
        {
            Id = Guid.NewGuid(),
            TenantId = f.TenantId,
            CustomerId = f.CustomerId,
            BottleTypeId = f.BottleTypeId,
            Balance = 5,
            TotalDeposit = 100m
        });
        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        inv.WithCustomers = 5;
        await f.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => f.ReturnBottle.Handle(new ReturnBottleCommand
        {
            CustomerId = f.CustomerId,
            BottleTypeId = f.BottleTypeId,
            Quantity = 2,
            RefundAmount = 150m, // Exceeds 100m total deposit
            User = "admin-1"
        }, CancellationToken.None));

        await f.ReturnBottle.Handle(new ReturnBottleCommand
        {
            CustomerId = f.CustomerId,
            BottleTypeId = f.BottleTypeId,
            Quantity = 2,
            RefundAmount = 40m,
            User = "admin-1",
            IdempotencyKey = "ret-1"
        }, CancellationToken.None);

        var bal = await f.Db.CustomerBottleBalances.SingleAsync(x => x.CustomerId == f.CustomerId);
        inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(3, bal.Balance);
        Assert.Equal(60m, bal.TotalDeposit);
        Assert.Equal(3, inv.WithCustomers);
        Assert.Equal(12, inv.EmptyBottles);
    }

    [Fact]
    public async Task Queries_ReadStoredBottleInventoryFullBottles()
    {
        var f = CreateFixture(initialFull: 120, initialEmpty: 35);
        // Intentionally diverge Product.QuantityInStock to confirm query reads BottleInventory.FullBottles directly
        var prod = await f.Db.Products.FindAsync(f.ProductId);
        prod!.QuantityInStock = 999;
        await f.Db.SaveChangesAsync();

        var list = await f.GetBottleInventory.Handle(new GetBottleInventoryQuery(), CancellationToken.None);
        var stats = await f.GetStats.Handle(new GetBottleDashboardStatsQuery(), CancellationToken.None);

        Assert.Single(list);
        Assert.Equal(120, list[0].FullBottles);
        Assert.Equal(35, list[0].EmptyBottles);
        Assert.Equal(120, stats.TotalFullBottles);
        Assert.Equal(35, stats.TotalEmptyBottles);
    }

    [Fact]
    public async Task CreateProductWithOpeningStock_IncreasesFullBottlesOnly()
    {
        var f = CreateFixture(initialFull: 100, initialEmpty: 40);

        await f.CreateProduct.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Stout 330ml",
            SKU = "STOUT-330",
            Price = 90m,
            Cost = 60m,
            QuantityInStock = 25,
            CategoryId = f.CategoryId,
            IsReturnable = true,
            BottleTypeId = f.BottleTypeId,
            IsActive = true
        }), CancellationToken.None);

        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(125, inv.FullBottles);
        Assert.Equal(40, inv.EmptyBottles);
    }

    [Fact]
    public async Task PurchaseComplete_And_Return_PreserveSupplierExchangeAndTrackSnapshots()
    {
        var f = CreateFixture(initialFull: 100, initialEmpty: 40);
        var sup = await f.Db.Suppliers.FirstAsync();

        var draft = await f.Purchases.AddAsync(new CreatePurchaseDto
        {
            SupplierId = sup.Id,
            PurchaseDate = DateTime.UtcNow,
            Items = [new PurchaseLineInputDto { ProductId = f.ProductId, Quantity = 10, UnitCost = 50m }]
        }, "admin-1");

        var completed = await f.Purchases.CompleteAsync(draft.Id, "admin-1");
        var inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(110, inv.FullBottles);
        Assert.Equal(30, inv.EmptyBottles);

        await f.Purchases.ReturnItemsAsync(completed.Id, new PurchaseReturnRequestDto
        {
            Notes = "Damaged batch",
            Items = [new PurchaseReturnLineDto { PurchaseItemId = completed.Items[0].Id, Quantity = 4 }]
        }, "admin-1");

        inv = await f.Db.BottleInventories.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        Assert.Equal(106, inv.FullBottles);
        Assert.Equal(34, inv.EmptyBottles);
    }

    [Fact]
    public async Task MultiTenant_BottleInventory_RemainsIsolated()
    {
        var dbName = $"BottleIso_{Guid.NewGuid()}";
        var f1 = CreateFixture(initialFull: 100, initialEmpty: 40, dbName: dbName);
        var t1 = f1.TenantId;
        var t2 = Guid.NewGuid();
        var bt2 = new BottleType { Id = Guid.NewGuid(), TenantId = t2, Name = "T2 Bottle", DepositAmount = 10m, IsActive = true };
        f1.Tenant.SetTenant(t2);
        f1.Db.Tenants.Add(new Tenant { Id = t2, Name = "Tenant 2", Code = "T2", IsActive = true, EnableBottleManagement = true });
        f1.Db.BottleTypes.Add(bt2);
        f1.Db.BottleInventories.Add(new BottleInventory { Id = Guid.NewGuid(), TenantId = t2, BottleTypeId = bt2.Id, FullBottles = 20, EmptyBottles = 5 });
        await f1.Db.SaveChangesAsync();

        f1.Tenant.SetTenant(t1);
        await f1.Inventory.AdjustStockAsync(f1.ProductId, null, 10, "T1 add", "admin-1");

        f1.Tenant.SetTenant(t2);
        var t2List = await f1.GetBottleInventory.Handle(new GetBottleInventoryQuery(), CancellationToken.None);
        Assert.Single(t2List);
        Assert.Equal(20, t2List[0].FullBottles);
        Assert.Equal(5, t2List[0].EmptyBottles);
    }

    [Fact]
    public async Task AddFullBottles_ValidProduct_IncreasesFullOnly_RecordsProductAndUser_AndRejectsInvalid()
    {
        var f = CreateFixture(initialFull: 100, initialEmpty: 40);

        // Add non-returnable product to confirm rejection
        var nonReturnable = new Product
        {
            Id = Guid.NewGuid(),
            TenantId = f.TenantId,
            Name = "Plastic Water",
            SKU = "PW-500",
            Price = 20m,
            Cost = 10m,
            QuantityInStock = 10,
            CategoryId = f.CategoryId,
            IsReturnable = false,
            BottleTypeId = null,
            IsActive = true
        };
        f.Db.Products.Add(nonReturnable);
        await f.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.AddFull.Handle(new AddFullBottlesCommand
            {
                ProductId = nonReturnable.Id,
                Quantity = 10,
                User = "manager-1"
            }, CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            f.AddFull.Handle(new AddFullBottlesCommand
            {
                ProductId = f.ProductId,
                Quantity = 0,
                User = "manager-1"
            }, CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            f.AddFull.Handle(new AddFullBottlesCommand
            {
                ProductId = f.ProductId,
                Quantity = -5,
                User = "manager-1"
            }, CancellationToken.None));

        var result = await f.AddFull.Handle(new AddFullBottlesCommand
        {
            ProductId = f.ProductId,
            Quantity = 25,
            Notes = "Restocked crate",
            User = "manager-1",
            IdempotencyKey = "add-full-1"
        }, CancellationToken.None);

        // Duplicate idempotency key must not double apply
        var dupResult = await f.AddFull.Handle(new AddFullBottlesCommand
        {
            ProductId = f.ProductId,
            Quantity = 25,
            Notes = "Retry",
            User = "manager-1",
            IdempotencyKey = "add-full-1"
        }, CancellationToken.None);

        Assert.Equal(125, result.FullBottles);
        Assert.Equal(40, result.EmptyBottles);
        Assert.Equal(165, result.TotalBottles);
        Assert.Equal(125, dupResult.FullBottles);

        // Product stock itself is unchanged by direct bottle inventory addition
        var prod = await f.Db.Products.FindAsync(f.ProductId);
        Assert.Equal(100, prod!.QuantityInStock);

        var txs = await f.GetTransactions.Handle(new GetBottleTransactionsQuery(), CancellationToken.None);
        Assert.Single(txs);
        Assert.Equal("Received", txs[0].TransactionType);
        Assert.Equal(25, txs[0].Quantity);
        Assert.Equal(100, txs[0].PreviousFullBottles);
        Assert.Equal(125, txs[0].NewFullBottles);
        Assert.Equal(40, txs[0].PreviousEmptyBottles);
        Assert.Equal(40, txs[0].NewEmptyBottles);
        Assert.Equal(f.ProductId, txs[0].ProductId);
        Assert.Equal("Beer 330ml", txs[0].ProductName);
        Assert.Equal("manager-1", txs[0].CreatedBy);
        Assert.Contains("Beer 330ml", txs[0].Notes);
    }

    [Fact]
    public async Task AddFullBottles_MultipleProductsSharingBottleType_UpdatesSingleInventoryRecord()
    {
        var f = CreateFixture(initialFull: 60, initialEmpty: 20);
        var prodA = await f.Db.Products.FindAsync(f.ProductId);
        prodA!.QuantityInStock = 30;
        var prodB = new Product
        {
            Id = Guid.NewGuid(),
            TenantId = f.TenantId,
            Name = "Soda 330ml",
            SKU = "SODA-330",
            Price = 50m,
            Cost = 30m,
            QuantityInStock = 20,
            CategoryId = f.CategoryId,
            IsReturnable = true,
            BottleTypeId = f.BottleTypeId,
            IsActive = true
        };
        f.Db.Products.Add(prodB);
        await f.Db.SaveChangesAsync();

        await f.AddFull.Handle(new AddFullBottlesCommand
        {
            ProductId = prodA.Id,
            Quantity = 15,
            User = "admin-1"
        }, CancellationToken.None);

        await f.AddFull.Handle(new AddFullBottlesCommand
        {
            ProductId = prodB.Id,
            Quantity = 25,
            User = "admin-2"
        }, CancellationToken.None);

        var inventories = await f.Db.BottleInventories.Where(x => x.BottleTypeId == f.BottleTypeId).ToListAsync();
        Assert.Single(inventories);
        Assert.Equal(100, inventories[0].FullBottles);
        Assert.Equal(20, inventories[0].EmptyBottles);

        var txs = await f.GetTransactions.Handle(new GetBottleTransactionsQuery(), CancellationToken.None);
        Assert.Equal(2, txs.Count);
        Assert.Contains(txs, t => t.ProductId == prodA.Id && t.Quantity == 15 && t.CreatedBy == "admin-1");
        Assert.Contains(txs, t => t.ProductId == prodB.Id && t.Quantity == 25 && t.CreatedBy == "admin-2");
    }

    [Fact]
    public async Task DecreaseFullBottles_ValidatesTotalStockAcrossAllProductsUsingBottleType()
    {
        // Prompt canonical scenario: Full=100, Product A=40, Product B=30, Required=70
        var f = CreateFixture(initialFull: 100, initialEmpty: 40);
        var prodA = await f.Db.Products.FindAsync(f.ProductId);
        prodA!.QuantityInStock = 40;
        var prodB = new Product
        {
            Id = Guid.NewGuid(),
            TenantId = f.TenantId,
            Name = "Product B",
            SKU = "PRODB-330",
            Price = 70m,
            Cost = 45m,
            QuantityInStock = 30,
            CategoryId = f.CategoryId,
            IsReturnable = true,
            BottleTypeId = f.BottleTypeId,
            IsActive = true
        };
        f.Db.Products.Add(prodB);
        await f.Db.SaveChangesAsync();

        var initialDto = (await f.GetBottleInventory.Handle(new GetBottleInventoryQuery(), CancellationToken.None)).Single();
        Assert.Equal(100, initialDto.FullBottles);
        Assert.Equal(40, initialDto.EmptyBottles);
        Assert.Equal(140, initialDto.TotalBottles);
        Assert.Equal(70, initialDto.RequiredFullBottles);
        Assert.Equal(30, initialDto.RemovableFullBottles);
        Assert.Equal(2, initialDto.LinkedProductsCount);

        // Decreasing 40 rejected (even when selecting only Product A whose stock is 40)
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.DecreaseFull.Handle(new DecreaseFullBottlesCommand
            {
                BottleTypeId = f.BottleTypeId,
                ProductId = prodA.Id,
                Quantity = 40,
                User = "admin-1"
            }, CancellationToken.None));
        Assert.Contains("70", ex.Message);
        Assert.Contains("30", ex.Message);

        // Decreasing 20 allowed -> remaining 80
        var after20 = await f.DecreaseFull.Handle(new DecreaseFullBottlesCommand
        {
            BottleTypeId = f.BottleTypeId,
            Quantity = 20,
            Notes = "Surplus removed",
            User = "admin-1",
            IdempotencyKey = "dec-20"
        }, CancellationToken.None);
        Assert.Equal(80, after20.FullBottles);
        Assert.Equal(10, after20.RemovableFullBottles);

        // Duplicate idempotency key does not decrease twice
        var dup20 = await f.DecreaseFull.Handle(new DecreaseFullBottlesCommand
        {
            BottleTypeId = f.BottleTypeId,
            Quantity = 20,
            User = "admin-1",
            IdempotencyKey = "dec-20"
        }, CancellationToken.None);
        Assert.Equal(80, dup20.FullBottles);

        // Decreasing 10 more allowed -> remaining 70 (exact match to required)
        var after30 = await f.DecreaseFull.Handle(new DecreaseFullBottlesCommand
        {
            BottleTypeId = f.BottleTypeId,
            Quantity = 10,
            User = "admin-1"
        }, CancellationToken.None);
        Assert.Equal(70, after30.FullBottles);
        Assert.Equal(0, after30.RemovableFullBottles);

        // Product stock now requires all available bottles -> decreasing even 1 is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.DecreaseFull.Handle(new DecreaseFullBottlesCommand
            {
                BottleTypeId = f.BottleTypeId,
                Quantity = 1,
                User = "admin-1"
            }, CancellationToken.None));

        // Increasing product stock raises required and prevents decrease even if bottles exist
        prodB.QuantityInStock = 50; // Required is now 90 (> 70 full)
        await f.Db.SaveChangesAsync();
        var updatedDto = (await f.GetBottleInventory.Handle(new GetBottleInventoryQuery(), CancellationToken.None)).Single();
        Assert.Equal(90, updatedDto.RequiredFullBottles);
        Assert.Equal(0, updatedDto.RemovableFullBottles);

        // Reducing product stock frees up removable full bottles
        prodB.QuantityInStock = 10; // Required is now 50 (<= 70 full => 20 removable)
        await f.Db.SaveChangesAsync();
        var freedDto = (await f.GetBottleInventory.Handle(new GetBottleInventoryQuery(), CancellationToken.None)).Single();
        Assert.Equal(50, freedDto.RequiredFullBottles);
        Assert.Equal(20, freedDto.RemovableFullBottles);

        var finalRes = await f.DecreaseFull.Handle(new DecreaseFullBottlesCommand
        {
            BottleTypeId = f.BottleTypeId,
            Quantity = 15,
            User = "admin-1"
        }, CancellationToken.None);
        Assert.Equal(55, finalRes.FullBottles);
        Assert.Equal(5, finalRes.RemovableFullBottles);
    }

    [Fact]
    public async Task DashboardStats_ReturnsTotalBottlesFullPlusEmpty_AndExcludesSoftDeletedBottleTypes()
    {
        var f = CreateFixture(initialFull: 85, initialEmpty: 35);
        var deletedBt = new BottleType
        {
            Id = Guid.NewGuid(),
            TenantId = f.TenantId,
            Name = "Deleted Type",
            IsActive = false,
            IsDeleted = true,
            DeletedAt = DateTime.UtcNow
        };
        f.Db.BottleTypes.Add(deletedBt);
        f.Db.BottleInventories.Add(new BottleInventory
        {
            Id = Guid.NewGuid(),
            TenantId = f.TenantId,
            BottleTypeId = deletedBt.Id,
            FullBottles = 500,
            EmptyBottles = 200
        });
        await f.Db.SaveChangesAsync();

        var stats = await f.GetStats.Handle(new GetBottleDashboardStatsQuery(), CancellationToken.None);
        Assert.Equal(1, stats.TotalBottleTypes);
        Assert.Equal(85, stats.TotalFullBottles);
        Assert.Equal(35, stats.TotalEmptyBottles);
        Assert.Equal(120, stats.TotalBottles);

        // Soft-deleted product name still resolves in historical bottle transaction DTO
        await f.AddFull.Handle(new AddFullBottlesCommand
        {
            ProductId = f.ProductId,
            Quantity = 5,
            User = "admin-1"
        }, CancellationToken.None);
        var prod = await f.Db.Products.FindAsync(f.ProductId);
        prod!.IsDeleted = true;
        prod.DeletedAt = DateTime.UtcNow;
        await f.Db.SaveChangesAsync();

        var txs = await f.GetTransactions.Handle(new GetBottleTransactionsQuery(), CancellationToken.None);
        Assert.Single(txs);
        Assert.Equal(f.ProductId, txs[0].ProductId);
        Assert.Equal("Beer 330ml", txs[0].ProductName);
    }

    [Fact]
    public async Task ConcurrentBottleDecreases_SerializeViaBottleTypeLock_AndPreventOverReduction()
    {
        // Simulates PostgreSQL pg_advisory_xact_lock using a SemaphoreSlim in InMemory provider tests
        var dbName = $"BottleConcurrency_{Guid.NewGuid()}";
        var tid = Guid.NewGuid();
        var btId = Guid.NewGuid();
        var catId = Guid.NewGuid();
        var prodId = Guid.NewGuid();
        var sharedLock = new SemaphoreSlim(1, 1);

        var seedOptions = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options;
        var seedTenant = new TestCurrentTenant();
        seedTenant.SetTenant(tid);
        using (var seedDb = new AppDbContext(seedOptions, seedTenant))
        {
            seedDb.Tenants.Add(new Tenant { Id = tid, Name = "T", Code = "C1", IsActive = true, EnableBottleManagement = true });
            seedDb.Categories.Add(new Category { Id = catId, TenantId = tid, Name = "Drinks", IsActive = true });
            seedDb.BottleTypes.Add(new BottleType { Id = btId, TenantId = tid, Name = "Shared 330ml", IsActive = true });
            seedDb.BottleInventories.Add(new BottleInventory { Id = Guid.NewGuid(), TenantId = tid, BottleTypeId = btId, FullBottles = 100, EmptyBottles = 20 });
            seedDb.Products.Add(new Product { Id = prodId, TenantId = tid, Name = "Drink A", SKU = "DA", Price = 10m, Cost = 5m, QuantityInStock = 70, CategoryId = catId, IsReturnable = true, BottleTypeId = btId, IsActive = true });
            seedDb.SaveChanges();
        }

        async Task<bool> TryDecrease20Async(string user)
        {
            var tenant = new TestCurrentTenant();
            tenant.SetTenant(tid);
            var opts = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options;
            using var db = new AppDbContext(opts, tenant);
            var uow = new LockingTestUnitOfWork(db, sharedLock);
            var bInvRepo = new GenericRepository<BottleInventory>(db);
            var bTxRepo = new GenericRepository<BottleTransaction>(db);
            var bBalRepo = new GenericRepository<CustomerBottleBalance>(db);
            var tenantRepo = new GenericRepository<Tenant>(db);
            var prodRepo = new GenericRepository<Product>(db);
            var sync = new BottleInventorySyncService(bInvRepo, bTxRepo, bBalRepo, tenantRepo, tenant, prodRepo, uow);
            var handler = new DecreaseFullBottlesCommandHandler(sync, bInvRepo, prodRepo, uow, currentTenant: tenant);
            try
            {
                await handler.Handle(new DecreaseFullBottlesCommand
                {
                    BottleTypeId = btId,
                    Quantity = 20,
                    User = user
                }, CancellationToken.None);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        // Only 30 bottles are removable (100 - 70), so exactly ONE of the two concurrent -20 requests must succeed!
        var results = await Task.WhenAll(TryDecrease20Async("u1"), TryDecrease20Async("u2"));
        Assert.Single(results, r => r);
        Assert.Single(results, r => !r);

        using var verifyDb = new AppDbContext(seedOptions, seedTenant);
        var inv = await verifyDb.BottleInventories.SingleAsync(x => x.BottleTypeId == btId);
        Assert.Equal(80, inv.FullBottles);
        Assert.Single(await verifyDb.BottleTransactions.ToListAsync());
    }

    private sealed class LockingTestUnitOfWork(AppDbContext db, SemaphoreSlim gate) : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => db.SaveChangesAsync(cancellationToken);

        public async Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken cancellationToken = default)
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                await operation();
            }
            finally
            {
                gate.Release();
            }
        }

        public Task AcquireBottleTypeLockAsync(Guid? tenantId, Guid bottleTypeId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    [Fact]
    public async Task DeleteBottleType_BlocksActiveProductsOrCustomerBalances_AndSoftDeletesWhenUnused()
    {
        var f = CreateFixture(initialFull: 0, initialEmpty: 0);
        var btRepo = new GenericRepository<BottleType>(f.Db);
        var prodRepo = new GenericRepository<Product>(f.Db);
        var balRepo = new GenericRepository<CustomerBottleBalance>(f.Db);
        var uow = new TestUnitOfWork(f.Db);
        var deleteHandler = new DeleteBottleTypeCommandHandler(btRepo, uow, prodRepo, balRepo);

        // Blocked while assigned to active product
        var prodEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            deleteHandler.Handle(new DeleteBottleTypeCommand { Id = f.BottleTypeId }, CancellationToken.None));
        Assert.Contains("active product", prodEx.Message);

        // Detach product, add unreturned customer balance -> blocked
        var prod = await f.Db.Products.FindAsync(f.ProductId);
        prod!.IsReturnable = false;
        prod.BottleTypeId = null;
        f.Db.CustomerBottleBalances.Add(new CustomerBottleBalance
        {
            Id = Guid.NewGuid(),
            TenantId = f.TenantId,
            CustomerId = f.CustomerId,
            BottleTypeId = f.BottleTypeId,
            Balance = 3,
            TotalDeposit = 60m
        });
        await f.Db.SaveChangesAsync();

        var balEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            deleteHandler.Handle(new DeleteBottleTypeCommand { Id = f.BottleTypeId }, CancellationToken.None));
        Assert.Contains("unreturned bottle", balEx.Message);

        // Clear balance -> soft delete succeeds and hides from active queries while keeping row in DB
        var bal = await f.Db.CustomerBottleBalances.SingleAsync(x => x.BottleTypeId == f.BottleTypeId);
        bal.Balance = 0;
        await f.Db.SaveChangesAsync();

        var deleted = await deleteHandler.Handle(new DeleteBottleTypeCommand { Id = f.BottleTypeId }, CancellationToken.None);
        Assert.True(deleted);

        var activeList = await f.Db.BottleTypes.ToListAsync();
        Assert.Empty(activeList);

        var rawRow = await f.Db.BottleTypes.IgnoreQueryFilters().SingleAsync(x => x.Id == f.BottleTypeId);
        Assert.True(rawRow.IsDeleted);
        Assert.False(rawRow.IsActive);
        Assert.NotNull(rawRow.DeletedAt);
    }
}
