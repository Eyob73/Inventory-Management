using System.Text.Json;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Inventory;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.DTOs.Purchase;
using Inventory_Management.Application.DTOs.Report;
using Inventory_Management.Application.DTOs.Sale;
using Inventory_Management.Application.DTOs.SaleItem;
using Inventory_Management.Application.Features.Products.Commands;
using Inventory_Management.Application.Features.Products.Queries;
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

public class StockCostingTests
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

    private sealed record TestFixture(
        AppDbContext Db,
        TestCurrentTenant Tenant,
        Guid CategoryId,
        Guid SupplierId,
        CreateProductCommandHandler CreateProduct,
        UpdateProductCommandHandler UpdateProduct,
        GetPagedProductsQueryHandler GetPagedProducts,
        InventoryService Inventory,
        PurchaseService Purchases,
        SaleService Sales,
        ReportService Reports,
        ProductVariantService Variants);

    private static TestFixture CreateFixture(Guid? tenantId = null, string? dbName = null)
    {
        var tid = tenantId ?? Guid.NewGuid();
        var tenant = new TestCurrentTenant();
        tenant.SetTenant(tid);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName ?? $"StockCosting_{Guid.NewGuid()}")
            .Options;

        var db = new AppDbContext(options, tenant);
        var uow = new TestUnitOfWork(db);

        db.Tenants.Add(new Tenant { Id = tid, Name = "Test Shop", Code = $"T-{tid.ToString("N")[..6]}", IsActive = true });
        var cat = new Category { Id = Guid.NewGuid(), TenantId = tid, Name = "General", IsActive = true };
        var sup = new Supplier { Id = Guid.NewGuid(), TenantId = tid, Name = "Main Supplier", ContactName = "Abebe", Email = $"sup-{tid:N}@test.et", PhoneNumber = $"09{Math.Abs(tid.GetHashCode()) % 100000000:D8}", Address = "Addis", IsActive = true };
        db.Categories.Add(cat);
        db.Suppliers.Add(sup);
        db.SaveChanges();

        var productRepo = new GenericRepository<Product>(db);
        var variantRepo = new GenericRepository<ProductVariant>(db);
        var attrRepo = new GenericRepository<VariantAttribute>(db);
        var valRepo = new GenericRepository<VariantAttributeValue>(db);
        var linkRepo = new GenericRepository<ProductVariantAttributeValue>(db);
        var purchaseRepo = new PurchaseRepository(db);
        var purchaseItemRepo = new GenericRepository<PurchaseItem>(db);
        var saleRepo = new SaleRepository(db);
        var saleItemRepo = new GenericRepository<SaleItem>(db);
        var txRepo = new GenericRepository<InventoryTransaction>(db);
        var batchRepo = new GenericRepository<StockBatch>(db);
        var allocRepo = new GenericRepository<StockBatchAllocation>(db);
        var tenantRepo = new GenericRepository<Tenant>(db);
        var catRepo = new GenericRepository<Category>(db);
        var supRepo = new GenericRepository<Supplier>(db);
        var custRepo = new GenericRepository<Customer>(db);
        var bottleTypeRepo = new GenericRepository<BottleType>(db);
        var bottleInvRepo = new GenericRepository<BottleInventory>(db);
        var bottleTxRepo = new GenericRepository<BottleTransaction>(db);
        var verifRepo = new GenericRepository<PaymentVerification>(db);

        var fileStorage = Mock.Of<IFileStorageService>();
        var notif = Mock.Of<INotificationService>();
        var queue = Mock.Of<IBackgroundTaskQueue>();
        var mediator = Mock.Of<IMediator>();
        var userSvc = new Mock<IUserService>();
        userSvc.Setup(u => u.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Inventory_Management.Application.DTOs.User.UserDto>());

        var variantSvc = new ProductVariantService(
            productRepo, variantRepo, attrRepo, valRepo, linkRepo, saleItemRepo, purchaseItemRepo,
            txRepo, tenantRepo, uow, fileStorage, NullLogger<ProductVariantService>.Instance,
            tenant, notif, queue, batchRepo);

        var createProduct = new CreateProductCommandHandler(
            productRepo, bottleTypeRepo, uow, fileStorage, notif, catRepo, supRepo,
            queue, tenant, variantSvc, variantRepo, txRepo, batchRepo);

        var updateProduct = new UpdateProductCommandHandler(
            productRepo, bottleTypeRepo, uow, fileStorage, catRepo, supRepo,
            notif, queue, tenant, variantSvc, variantRepo);

        var getPaged = new GetPagedProductsQueryHandler(
            productRepo, purchaseItemRepo, variantRepo, tenantRepo, tenant, batchRepo);

        var invSvc = new InventoryService(
            productRepo, txRepo, tenantRepo, tenant, uow, notif, queue,
            variantRepo, batchRepo, allocRepo, purchaseItemRepo);

        var purchaseSvc = new PurchaseService(
            purchaseRepo, purchaseItemRepo, supRepo, productRepo, invSvc, uow, notif,
            bottleInvRepo, bottleTxRepo, tenant, tenantRepo, queue, variantRepo, batchRepo, allocRepo);

        var saleSvc = new SaleService(
            saleRepo, productRepo, custRepo, verifRepo, invSvc, uow, notif,
            queue, tenant, mediator, variantRepo, batchRepo, allocRepo, txRepo);

        var reportSvc = new ReportService(
            saleRepo, saleItemRepo, purchaseRepo, purchaseItemRepo, productRepo, custRepo, supRepo,
            txRepo, userSvc.Object, variantRepo, tenantRepo, tenant, batchRepo);

        return new TestFixture(db, tenant, cat.Id, sup.Id, createProduct, updateProduct, getPaged, invSvc, purchaseSvc, saleSvc, reportSvc, variantSvc);
    }

    [Fact]
    public async Task FifoMultiBatch_Valuation_Cogs_DefaultOverride_AndHistoricalPreservation()
    {
        var f = CreateFixture();

        // 1. Create product with default cost 95 ETB and zero opening stock
        var product = await f.CreateProduct.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Product A",
            SKU = "PROD-A",
            Price = 200m,
            Cost = 95m,
            QuantityInStock = 0,
            CategoryId = f.CategoryId,
            SupplierId = f.SupplierId
        }), CancellationToken.None);

        // 2. Purchase 1: 10 @ 100 ETB (explicit override)
        var po1 = await f.Purchases.AddAsync(new CreatePurchaseDto
        {
            SupplierId = f.SupplierId,
            PurchaseDate = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc),
            Items = [new() { ProductId = product.Id, Quantity = 10, UnitCost = 100m }]
        }, "mgr");
        await f.Purchases.CompleteAsync(po1.Id, "mgr");

        // 3. Purchase 2: 20 @ 120 ETB
        var po2 = await f.Purchases.AddAsync(new CreatePurchaseDto
        {
            SupplierId = f.SupplierId,
            PurchaseDate = new DateTime(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc),
            Items = [new() { ProductId = product.Id, Quantity = 20, UnitCost = 120m }]
        }, "mgr");
        await f.Purchases.CompleteAsync(po2.Id, "mgr");

        // 4. Purchase 3: 15 @ 110 ETB
        var po3 = await f.Purchases.AddAsync(new CreatePurchaseDto
        {
            SupplierId = f.SupplierId,
            PurchaseDate = new DateTime(2026, 1, 3, 10, 0, 0, DateTimeKind.Utc),
            Items = [new() { ProductId = product.Id, Quantity = 15, UnitCost = 110m }]
        }, "mgr");
        await f.Purchases.CompleteAsync(po3.Id, "mgr");

        // Total valuation: 10*100 + 20*120 + 15*110 = 1000 + 2400 + 1650 = 5050.00 ETB
        var batchesBeforeSale = await f.Inventory.GetProductBatchesAsync(product.Id);
        Assert.Equal(45, batchesBeforeSale.TotalQuantity);
        Assert.Equal(5050.00m, batchesBeforeSale.TotalValue);
        Assert.Equal(3, batchesBeforeSale.Batches.Count);

        var invBefore = await f.Reports.GetInventoryAsync(new ReportFilterDto());
        Assert.Equal(5050.00m, invBefore.Summary.InventoryValue);

        var pagedBefore = await f.GetPagedProducts.Handle(new GetPagedProductsQuery(new PagedRequest { Page = 1, PageSize = 10 }, IncludeCost: true), CancellationToken.None);
        Assert.Equal(5050.00m, pagedBefore.TotalInventoryValue);

        // 5. Sell 12 units -> FIFO consumes 10 @ 100 (1000) + 2 @ 120 (240) = 1240.00 COGS
        var sale = await f.Sales.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 2400m,
            Items = [new() { ProductId = product.Id, Quantity = 12, UnitPrice = 200m }]
        }, "cashier-1", "Cashier", includeCost: true);

        var soldLine = sale.Items.Single();
        Assert.Equal(1240.00m, soldLine.TotalCost);
        Assert.Equal(103.33m, soldLine.UnitCost);

        // Remaining stock: 18 @ 120 (2160) + 15 @ 110 (1650) = 3810.00 ETB
        var batchesAfterSale = await f.Inventory.GetProductBatchesAsync(product.Id);
        Assert.Equal(33, batchesAfterSale.TotalQuantity);
        Assert.Equal(3810.00m, batchesAfterSale.TotalValue);
        Assert.Equal(2, batchesAfterSale.Batches.Count);
        Assert.Equal(18, batchesAfterSale.Batches[0].RemainingQuantity);
        Assert.Equal(120m, batchesAfterSale.Batches[0].UnitCost);
        Assert.Equal(15, batchesAfterSale.Batches[1].RemainingQuantity);
        Assert.Equal(110m, batchesAfterSale.Batches[1].UnitCost);

        // 6. Change default product cost to 500 ETB -> historical batches and sale COGS MUST NOT change!
        await f.UpdateProduct.Handle(new UpdateProductCommand(new UpdateProductDto
        {
            Id = product.Id,
            Name = "Product A",
            SKU = "PROD-A",
            Price = 200m,
            Cost = 500m,
            CategoryId = f.CategoryId,
            SupplierId = f.SupplierId
        }), CancellationToken.None);

        var batchesAfterEdit = await f.Inventory.GetProductBatchesAsync(product.Id);
        Assert.Equal(500m, batchesAfterEdit.DefaultCost);
        Assert.Equal(3810.00m, batchesAfterEdit.TotalValue);

        var profitReport = await f.Reports.GetProfitAsync(new ReportFilterDto { StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) });
        Assert.Equal(2400.00m, profitReport.TotalRevenue);
        Assert.Equal(1240.00m, profitReport.TotalCogs);
        Assert.Equal(1160.00m, profitReport.GrossProfit);

        // 7. Purchase without specifying cost -> uses updated default cost 500 ETB
        var poDefault = await f.Purchases.AddAsync(new CreatePurchaseDto
        {
            SupplierId = f.SupplierId,
            Items = [new() { ProductId = product.Id, Quantity = 2, UnitCost = null }]
        }, "mgr");
        Assert.Equal(500m, poDefault.Items.Single().UnitCost);
        await f.Purchases.CompleteAsync(poDefault.Id, "mgr");

        var batchesAfterDefaultPo = await f.Inventory.GetProductBatchesAsync(product.Id);
        Assert.Equal(35, batchesAfterDefaultPo.TotalQuantity);
        Assert.Equal(4810.00m, batchesAfterDefaultPo.TotalValue); // 3810 + 1000

        // Historical sale COGS is STILL 1240.00!
        var profitAfterDefaultPo = await f.Reports.GetProfitAsync(new ReportFilterDto { StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) });
        Assert.Equal(1240.00m, profitAfterDefaultPo.TotalCogs);

        // 8. Cannot cancel PO1 or PO2 because units from those batches were already sold
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Purchases.CancelAsync(po1.Id, "mgr"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Purchases.CancelAsync(po2.Id, "mgr"));

        // 9. Partial purchase return on PO2 (return 5 of remaining 18 @ 120 = 600 ETB)
        var po2Loaded = await f.Purchases.GetByIdAsync(po2.Id);
        var po2Line = po2Loaded.Items.Single();
        var po2Returned = await f.Purchases.ReturnItemsAsync(po2.Id, new PurchaseReturnRequestDto
        {
            Notes = "Damaged carton",
            Items = [new() { PurchaseItemId = po2Line.Id, Quantity = 5 }]
        }, "mgr");
        Assert.Equal(5, po2Returned.Items.Single().ReturnedQuantity);
        Assert.Equal(13, po2Returned.Items.Single().BatchRemainingQuantity);
        Assert.Equal(4210.00m, (await f.Inventory.GetProductBatchesAsync(product.Id)).TotalValue); // 4810 - 600

        // 10. Partial sales return (return 5 of 12 sold -> restores 2 @ 120 (240) + 3 @ 100 (300) = 540 ETB cost!)
        var afterReturn = await f.Sales.ReturnItemsAsync(sale.Id, new SaleReturnRequestDto
        {
            Notes = "Customer changed mind",
            Items = [new() { SaleItemId = soldLine.Id, Quantity = 5 }]
        }, "mgr", "Manager");

        Assert.Equal(5, afterReturn.Items.Single().ReturnedQuantity);
        Assert.Equal(540.00m, afterReturn.Items.Single().ReturnedTotalCost);
        Assert.Equal(1000.00m, afterReturn.ReturnedAmount); // 5/12 * 2400 = 1000
        Assert.Equal("Completed", afterReturn.Status);

        // Net profit report: revenue 1400, cogs 1240 - 540 = 700, gross profit 700
        var profitAfterReturn = await f.Reports.GetProfitAsync(new ReportFilterDto { StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) });
        Assert.Equal(1400.00m, profitAfterReturn.TotalRevenue);
        Assert.Equal(700.00m, profitAfterReturn.TotalCogs);
        Assert.Equal(700.00m, profitAfterReturn.GrossProfit);

        // Remaining stock: 30 + 5 = 35 units, value 4210 + 540 = 4750.00 ETB
        var finalBatches = await f.Inventory.GetProductBatchesAsync(product.Id);
        Assert.Equal(35, finalBatches.TotalQuantity);
        Assert.Equal(4750.00m, finalBatches.TotalValue);

        // 11. Full cancel of partially-returned sale restores ONLY the remaining 7 units (700 ETB)
        await f.Sales.CancelSaleAsync(sale.Id, "mgr", "Manager");
        var finalAfterCancel = await f.Inventory.GetProductBatchesAsync(product.Id);
        Assert.Equal(42, finalAfterCancel.TotalQuantity);
        Assert.Equal(5450.00m, finalAfterCancel.TotalValue); // 4750 + 700
    }

    [Fact]
    public async Task ManualAdjustments_IdempotencyKeys_AndSalesRoleCostMasking()
    {
        var f = CreateFixture();

        var product = await f.CreateProduct.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Juice Box",
            SKU = "JUICE-1",
            Price = 100m,
            Cost = 60m,
            QuantityInStock = 5, // Opening stock batch: 5 @ 60 = 300
            CategoryId = f.CategoryId
        }), CancellationToken.None);

        // Add stock with custom cost 80 ETB + idempotency key
        await f.Inventory.AdjustStockAsync(product.Id, null, 10, "Special lot", "mgr", unitCost: 80m, idempotencyKey: "adj-key-1");
        // Replay exact same key -> MUST be ignored (no duplicate stock!)
        await f.Inventory.AdjustStockAsync(product.Id, null, 10, "Special lot", "mgr", unitCost: 80m, idempotencyKey: "adj-key-1");

        var batches = await f.Inventory.GetProductBatchesAsync(product.Id);
        Assert.Equal(15, batches.TotalQuantity);
        Assert.Equal(1100.00m, batches.TotalValue); // 5*60 + 10*80

        // Reject negative unit cost
        await Assert.ThrowsAsync<ArgumentException>(() =>
            f.Inventory.AdjustStockAsync(product.Id, null, 5, "Bad cost", "mgr", unitCost: -10m));

        // Remove 3 units targeting the second (80 ETB) batch explicitly
        var batch80 = batches.Batches.Single(b => b.UnitCost == 80m);
        await f.Inventory.AdjustStockAsync(product.Id, null, -3, "Damaged in lot 2", "mgr", unitCost: null, stockBatchId: batch80.Id);

        var afterAdj = await f.Inventory.GetProductBatchesAsync(product.Id);
        Assert.Equal(12, afterAdj.TotalQuantity);
        Assert.Equal(860.00m, afterAdj.TotalValue); // 5*60 + 7*80

        // Idempotent Purchase create
        var p1 = await f.Purchases.AddAsync(new CreatePurchaseDto
        {
            IdempotencyKey = "po-key-1",
            Items = [new() { ProductId = product.Id, Quantity = 4, UnitCost = 70m }]
        }, "mgr");
        var p2 = await f.Purchases.AddAsync(new CreatePurchaseDto
        {
            IdempotencyKey = "po-key-1",
            Items = [new() { ProductId = product.Id, Quantity = 4, UnitCost = 70m }]
        }, "mgr");
        Assert.Equal(p1.Id, p2.Id);

        // Idempotent Sale create + Sales role cost masking
        var s1 = await f.Sales.CreateSaleAsync(new CreateSaleDto
        {
            IdempotencyKey = "sale-key-1",
            PaymentMethod = "Cash",
            AmountReceived = 200m,
            Items = [new() { ProductId = product.Id, Quantity = 2, UnitPrice = 100m }]
        }, "cashier-1", "Cashier", includeCost: false);
        var s2 = await f.Sales.CreateSaleAsync(new CreateSaleDto
        {
            IdempotencyKey = "sale-key-1",
            PaymentMethod = "Cash",
            AmountReceived = 200m,
            Items = [new() { ProductId = product.Id, Quantity = 2, UnitPrice = 100m }]
        }, "cashier-1", "Cashier", includeCost: false);

        Assert.Equal(s1.Id, s2.Id);
        Assert.Null(s1.Items.Single().UnitCost);
        Assert.Null(s1.Items.Single().TotalCost);

        // Admin/Manager view sees exact snapshotted cost (2 @ 60 = 120)
        var sAdmin = await f.Sales.GetByIdAsync(s1.Id, includeCost: true);
        Assert.Equal(60.00m, sAdmin.Items.Single().UnitCost);
        Assert.Equal(120.00m, sAdmin.Items.Single().TotalCost);

        // Stock only deducted once (12 - 2 = 10)
        Assert.Equal(10, (await f.Inventory.GetProductBatchesAsync(product.Id)).TotalQuantity);
    }

    [Fact]
    public async Task VariantPurchasePricePreservedOnEdit_AndMultiTenantBatchIsolation()
    {
        var dbName = $"SharedTenantCosting_{Guid.NewGuid()}";
        var fA = CreateFixture(Guid.NewGuid(), dbName);
        var fB = CreateFixture(Guid.NewGuid(), dbName);

        var shirt = await fA.CreateProduct.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Shirt",
            SKU = "SHIRT",
            CategoryId = fA.CategoryId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "SHIRT-M", Price = 500m, Cost = 300m, StockQuantity = 5, Attributes = [new() { AttributeName = "Size", Value = "M" }] }
            })
        }), CancellationToken.None);
        var vM = shirt.Variants.Single();

        // Complete purchase at 350 -> PurchasePrice becomes 350
        var po = await fA.Purchases.AddAsync(new CreatePurchaseDto
        {
            Items = [new() { ProductId = shirt.Id, ProductVariantId = vM.Id, Quantity = 5, UnitCost = 350m }]
        }, "mgr-a");
        await fA.Purchases.CompleteAsync(po.Id, "mgr-a");

        // Edit variant without supplying PurchasePrice -> MUST preserve 350 (not overwrite with Cost 320)!
        await fA.Variants.UpdateVariantAsync(new UpdateProductVariantDto
        {
            Id = vM.Id,
            SKU = "SHIRT-M",
            Price = 520m,
            Cost = 320m,
            PurchasePrice = null,
            IsActive = true,
            Attributes = [new() { AttributeName = "Size", Value = "M" }]
        });

        var reloaded = await fA.Db.ProductVariants.AsNoTracking().FirstAsync(v => v.Id == vM.Id);
        Assert.Equal(320m, reloaded.Cost);
        Assert.Equal(350m, reloaded.PurchasePrice);

        // Tenant A has 2 batches (5 @ 300 + 5 @ 350 = 3250); Tenant B MUST see 0 batches!
        var batchesA = await fA.Inventory.GetBatchesAsync(new StockBatchFilterDto());
        var batchesB = await fB.Inventory.GetBatchesAsync(new StockBatchFilterDto());
        Assert.Equal(2, batchesA.TotalCount);
        Assert.Equal(0, batchesB.TotalCount);
    }
}
