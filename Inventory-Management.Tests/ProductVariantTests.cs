using System.Text.Json;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Inventory;
using Inventory_Management.Application.DTOs.Payment;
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

namespace Inventory_Management.Tests;

public class ProductVariantTests
{
    private sealed class TestCurrentTenant : ICurrentTenant
    {
        public Guid? TenantId { get; private set; }
        public void SetTenant(Guid tenantId) => TenantId = tenantId;
    }

    private sealed class TestUnitOfWork : IUnitOfWork
    {
        private readonly AppDbContext _db;
        public TestUnitOfWork(AppDbContext db) => _db = db;
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
        public Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken ct = default) => operation();
    }

    private static (AppDbContext Db, TestCurrentTenant Tenant, Guid CategoryId, Guid SupplierId) CreateTestContext(
        Guid? tenantId = null,
        string? dbName = null,
        bool seedCatalogRefs = true)
    {
        var resolvedTenantId = tenantId ?? Guid.NewGuid();
        var tenantCtx = new TestCurrentTenant();
        tenantCtx.SetTenant(resolvedTenantId);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName ?? $"VariantTests_{Guid.NewGuid()}")
            .Options;

        var db = new AppDbContext(options, tenantCtx);
        var categoryId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();

        if (seedCatalogRefs)
        {
            db.Tenants.Add(new Tenant
            {
                Id = resolvedTenantId,
                Name = "Test Store",
                Code = $"TS-{resolvedTenantId:N}"[..12],
                LowStockThreshold = 5
            });
            db.Categories.Add(new Category
            {
                Id = categoryId,
                TenantId = resolvedTenantId,
                Name = "Apparel"
            });
            db.Suppliers.Add(new Supplier
            {
                Id = supplierId,
                TenantId = resolvedTenantId,
                Name = "Default Supplier",
                IsActive = true
            });
            db.SaveChanges();
        }

        return (db, tenantCtx, categoryId, supplierId);
    }

    private static ProductVariantService CreateVariantService(
        AppDbContext db,
        ICurrentTenant tenant,
        INotificationService? notificationService = null)
        => new(
            new GenericRepository<Product>(db),
            new GenericRepository<ProductVariant>(db),
            new GenericRepository<VariantAttribute>(db),
            new GenericRepository<VariantAttributeValue>(db),
            new GenericRepository<ProductVariantAttributeValue>(db),
            new GenericRepository<SaleItem>(db),
            new GenericRepository<PurchaseItem>(db),
            new GenericRepository<InventoryTransaction>(db),
            new GenericRepository<Tenant>(db),
            new TestUnitOfWork(db),
            Mock.Of<IFileStorageService>(),
            NullLogger<ProductVariantService>.Instance,
            tenant,
            notificationService);

    private static CreateProductCommandHandler CreateProductHandler(AppDbContext db, ICurrentTenant tenant)
        => new(
            new GenericRepository<Product>(db),
            new GenericRepository<BottleType>(db),
            new TestUnitOfWork(db),
            Mock.Of<IFileStorageService>(),
            Mock.Of<INotificationService>(),
            new GenericRepository<Category>(db),
            new GenericRepository<Supplier>(db),
            Mock.Of<IBackgroundTaskQueue>(),
            tenant,
            CreateVariantService(db, tenant),
            new GenericRepository<ProductVariant>(db),
            new GenericRepository<InventoryTransaction>(db));

    private static UpdateProductCommandHandler UpdateProductHandler(AppDbContext db, ICurrentTenant tenant)
        => new(
            new GenericRepository<Product>(db),
            new GenericRepository<BottleType>(db),
            new TestUnitOfWork(db),
            Mock.Of<IFileStorageService>(),
            new GenericRepository<Category>(db),
            new GenericRepository<Supplier>(db),
            Mock.Of<INotificationService>(),
            Mock.Of<IBackgroundTaskQueue>(),
            tenant,
            CreateVariantService(db, tenant),
            new GenericRepository<ProductVariant>(db));

    private static InventoryService CreateInventoryService(
        AppDbContext db,
        ICurrentTenant tenant,
        INotificationService? notificationService = null)
        => new(
            new GenericRepository<Product>(db),
            new GenericRepository<InventoryTransaction>(db),
            new GenericRepository<Tenant>(db),
            tenant,
            new TestUnitOfWork(db),
            notificationService ?? Mock.Of<INotificationService>(),
            null!,
            new GenericRepository<ProductVariant>(db));

    private static PurchaseService CreatePurchaseService(AppDbContext db, ICurrentTenant tenant, IInventoryService inventoryService)
        => new(
            new PurchaseRepository(db),
            new GenericRepository<PurchaseItem>(db),
            new GenericRepository<Supplier>(db),
            new GenericRepository<Product>(db),
            inventoryService,
            new TestUnitOfWork(db),
            Mock.Of<INotificationService>(),
            new GenericRepository<BottleInventory>(db),
            new GenericRepository<BottleTransaction>(db),
            tenant,
            new GenericRepository<Tenant>(db),
            Mock.Of<IBackgroundTaskQueue>(),
            new GenericRepository<ProductVariant>(db));

    private static SaleService CreateSaleService(AppDbContext db, ICurrentTenant tenant, IInventoryService inventoryService)
        => new(
            new SaleRepository(db),
            new GenericRepository<Product>(db),
            new GenericRepository<Customer>(db),
            new GenericRepository<PaymentVerification>(db),
            inventoryService,
            new TestUnitOfWork(db),
            Mock.Of<INotificationService>(),
            Mock.Of<IBackgroundTaskQueue>(),
            tenant,
            Mock.Of<IMediator>(),
            new GenericRepository<ProductVariant>(db));

    private static ReportService CreateReportService(AppDbContext db, ICurrentTenant tenant)
    {
        var userServiceMock = new Mock<IUserService>();
        userServiceMock.Setup(u => u.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Inventory_Management.Application.DTOs.User.UserDto>());

        return new ReportService(
            new GenericRepository<Sale>(db),
            new GenericRepository<SaleItem>(db),
            new GenericRepository<Purchase>(db),
            new GenericRepository<PurchaseItem>(db),
            new GenericRepository<Product>(db),
            new GenericRepository<Customer>(db),
            new GenericRepository<Supplier>(db),
            new GenericRepository<InventoryTransaction>(db),
            userServiceMock.Object,
            new GenericRepository<ProductVariant>(db),
            new GenericRepository<Tenant>(db),
            tenant);
    }

    private static List<UpsertProductVariantItemDto> BuildClothingVariants() =>
    [
        new()
        {
            SKU = "TSH-S-BLK", Barcode = "100001", Price = 550m, Cost = 300m, PurchasePrice = 290m,
            StockQuantity = 20, MinimumStockLevel = 5, MaximumStockLevel = 100, ReorderLevel = 5, IsActive = true,
            Attributes = [new() { AttributeName = "Size", Value = "S" }, new() { AttributeName = "Color", Value = "Black" }]
        },
        new()
        {
            SKU = "TSH-S-WHT", Barcode = "100002", Price = 550m, Cost = 300m, PurchasePrice = 290m,
            StockQuantity = 10, MinimumStockLevel = 5, MaximumStockLevel = 100, ReorderLevel = 5, IsActive = true,
            Attributes = [new() { AttributeName = "Size", Value = "S" }, new() { AttributeName = "Color", Value = "White" }]
        },
        new()
        {
            SKU = "TSH-M-BLK", Barcode = "100003", Price = 575m, Cost = 310m, PurchasePrice = 305m,
            StockQuantity = 15, MinimumStockLevel = 5, MaximumStockLevel = 100, ReorderLevel = 5, IsActive = true,
            Attributes = [new() { AttributeName = "Size", Value = "M" }, new() { AttributeName = "Color", Value = "Black" }]
        },
        new()
        {
            SKU = "TSH-L-BLK", Barcode = "100004", Price = 600m, Cost = 320m, PurchasePrice = 315m,
            StockQuantity = 10, MinimumStockLevel = 5, MaximumStockLevel = 100, ReorderLevel = 5, IsActive = true,
            Attributes = [new() { AttributeName = "Size", Value = "L" }, new() { AttributeName = "Color", Value = "Black" }]
        }
    ];

    [Fact]
    public async Task CreateSimpleProduct_WithoutVariants_PreservesSimpleWorkflowAndLogsOpeningStock()
    {
        var (db, tenant, catId, supId) = CreateTestContext();
        var handler = CreateProductHandler(db, tenant);

        var created = await handler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Classic Mug",
            SKU = "MUG-001",
            Barcode = "888001",
            Price = 150m,
            Cost = 80m,
            QuantityInStock = 12,
            MinimumStock = 3,
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = false
        }), CancellationToken.None);

        Assert.False(created.HasVariants);
        Assert.Equal(12, created.QuantityInStock);
        Assert.Equal(0, created.VariantCount);
        Assert.Empty(created.Variants);

        var tx = await db.InventoryTransactions.SingleAsync();
        Assert.Equal(created.Id, tx.ProductId);
        Assert.Null(tx.ProductVariantId);
        Assert.Equal(12, tx.NewQuantity);
    }

    [Fact]
    public async Task CreateVariantProduct_SingleAndMultiAttributes_GeneratesAttributesAndAggregatesParentStock()
    {
        var (db, tenant, catId, supId) = CreateTestContext();
        var handler = CreateProductHandler(db, tenant);

        // Single-attribute product (Beverages: Coca-Cola 300ml / 500ml / 1L)
        var cola = await handler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Coca-Cola",
            SKU = "COKE",
            Price = 40m,
            Cost = 25m,
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "COKE-300", Price = 35m, Cost = 20m, StockQuantity = 24, Attributes = [new() { AttributeName = "Size", Value = "300ml" }] },
                new() { SKU = "COKE-500", Price = 45m, Cost = 27m, StockQuantity = 30, Attributes = [new() { AttributeName = "Size", Value = "500ml" }] },
                new() { SKU = "COKE-1L", Price = 75m, Cost = 48m, StockQuantity = 12, Attributes = [new() { AttributeName = "Size", Value = "1L" }] }
            })
        }), CancellationToken.None);

        Assert.True(cola.HasVariants);
        Assert.Equal(3, cola.VariantCount);
        Assert.Equal(66, cola.QuantityInStock);
        Assert.Equal(35m, cola.MinVariantPrice);
        Assert.Equal(75m, cola.MaxVariantPrice);

        // Multi-attribute product (Clothing: T-Shirt Size x Color)
        var shirt = await handler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Cotton T-Shirt",
            SKU = "TSHIRT",
            Price = 550m,
            Cost = 300m,
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(BuildClothingVariants())
        }), CancellationToken.None);

        Assert.True(shirt.HasVariants);
        Assert.Equal(4, shirt.VariantCount);
        Assert.Equal(55, shirt.QuantityInStock);
        Assert.Equal(2, shirt.VariantAttributes.Count);
        Assert.Contains(shirt.VariantAttributes, a => a.AttributeName == "Size");
        Assert.Contains(shirt.VariantAttributes, a => a.AttributeName == "Color");
        Assert.Equal(7, await db.InventoryTransactions.CountAsync()); // 3 + 4 opening stock movements
    }

    [Fact]
    public async Task VariantValidation_PreventsDuplicateCombinationsDuplicateSkusAndDuplicateBarcodes()
    {
        var (db, tenant, catId, _) = CreateTestContext();
        var handler = CreateProductHandler(db, tenant);

        // Duplicate combination (different attribute ordering still produces identical CombinationKey)
        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Laptop",
            SKU = "LAP-01",
            CategoryId = catId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "LAP-8-256-A", Price = 40000m, Cost = 30000m, Attributes = [new() { AttributeName = "RAM", Value = "8GB" }, new() { AttributeName = "Storage", Value = "256GB" }] },
                new() { SKU = "LAP-8-256-B", Price = 41000m, Cost = 30000m, Attributes = [new() { AttributeName = "Storage", Value = "256GB" }, new() { AttributeName = "RAM", Value = "8GB" }] }
            })
        }), CancellationToken.None));

        // Create valid product first
        var valid = await handler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Laptop",
            SKU = "LAP-BASE",
            Barcode = "999000",
            CategoryId = catId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "LAP-16-512", Barcode = "999111", Price = 55000m, Cost = 42000m, StockQuantity = 5, Attributes = [new() { AttributeName = "RAM", Value = "16GB" }, new() { AttributeName = "Storage", Value = "512GB" }] }
            })
        }), CancellationToken.None);

        // Attempt creating another product using variant's SKU
        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Conflicting Simple",
            SKU = "LAP-16-512",
            CategoryId = catId,
            Price = 100m,
            Cost = 50m
        }), CancellationToken.None));

        // Attempt adding variant reusing parent's Barcode
        var variantSvc = CreateVariantService(db, tenant);
        await Assert.ThrowsAsync<ArgumentException>(() => variantSvc.CreateVariantAsync(new CreateProductVariantDto
        {
            ProductId = valid.Id,
            SKU = "LAP-32-1TB",
            Barcode = "999000",
            Price = 70000m,
            Cost = 55000m,
            Attributes = [new() { AttributeName = "RAM", Value = "32GB" }, new() { AttributeName = "Storage", Value = "1TB" }]
        }));
    }

    [Fact]
    public async Task EditProductAndVariants_PreservesIdsArchivesWithHistoryPermanentlyDeletesUnusedAndAllowsDeactivation()
    {
        var (db, tenant, catId, supId) = CreateTestContext();
        var createHandler = CreateProductHandler(db, tenant);
        var updateHandler = UpdateProductHandler(db, tenant);
        var invSvc = CreateInventoryService(db, tenant);
        var saleSvc = CreateSaleService(db, tenant, invSvc);
        var variantSvc = CreateVariantService(db, tenant);

        var shirt = await createHandler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Running Shoes",
            SKU = "SHOE-01",
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "SHOE-40-BLK", Price = 2500m, Cost = 1500m, StockQuantity = 10, Attributes = [new() { AttributeName = "Size", Value = "40" }, new() { AttributeName = "Color", Value = "Black" }] },
                new() { SKU = "SHOE-41-WHT", Price = 2500m, Cost = 1500m, StockQuantity = 0, Attributes = [new() { AttributeName = "Size", Value = "41" }, new() { AttributeName = "Color", Value = "White" }] }
            })
        }), CancellationToken.None);

        var shoe40 = shirt.Variants.Single(v => v.SKU == "SHOE-40-BLK");
        var shoe41 = shirt.Variants.Single(v => v.SKU == "SHOE-41-WHT");

        // Record a sale on shoe40 -> gives shoe40 transaction history
        await saleSvc.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 2500m,
            Items = [new CreateSaleItemDto { ProductId = shirt.Id, ProductVariantId = shoe40.Id, Quantity = 1, UnitPrice = 2500m }]
        }, "cashier-1", "Cashier");

        // Updating product keeping shoe40, removing unused shoe41 (no history), and adding shoe42
        // must preserve shoe40's ID & 9 stock, and permanently delete unused shoe41.
        var updated = await updateHandler.Handle(new UpdateProductCommand(new UpdateProductDto
        {
            Id = shirt.Id,
            Name = "Running Shoes Pro",
            SKU = "SHOE-01",
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = true,
            IsActive = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new()
                {
                    Id = shoe40.Id, SKU = "SHOE-40-BLK-NEW", Price = 2700m, Cost = 1550m, PurchasePrice = 1550m,
                    MinimumStockLevel = 3, ReorderLevel = 4, IsActive = false,
                    Attributes = [new() { AttributeName = "Size", Value = "40" }, new() { AttributeName = "Color", Value = "Black" }]
                },
                new()
                {
                    SKU = "SHOE-42-GRY", Price = 2800m, Cost = 1600m, StockQuantity = 8, IsActive = true,
                    Attributes = [new() { AttributeName = "Size", Value = "42" }, new() { AttributeName = "Color", Value = "Gray" }]
                }
            })
        }), CancellationToken.None);

        Assert.Equal(2, updated.VariantCount);
        var updatedShoe40 = updated.Variants.Single(v => v.Id == shoe40.Id);
        Assert.Equal("SHOE-40-BLK-NEW", updatedShoe40.SKU);
        Assert.Equal(9, updatedShoe40.StockQuantity); // Concurrent stock preserved
        Assert.False(updatedShoe40.IsActive);
        Assert.Equal(17, updated.QuantityInStock); // 9 + 8
        Assert.DoesNotContain(updated.Variants, v => v.Id == shoe41.Id);
        Assert.Null(await db.ProductVariants.IgnoreQueryFilters().FirstOrDefaultAsync(v => v.Id == shoe41.Id));

        // Removing shoe40 (with sale history) via DeleteVariantAsync must safely soft-delete/archive it
        var removeResult = await variantSvc.DeleteVariantAsync(shoe40.Id, "admin@test.et");
        Assert.True(removeResult.SoftDeleted);
        Assert.False(removeResult.PermanentlyDeleted);
        var archivedShoe40 = await db.ProductVariants.IgnoreQueryFilters().FirstOrDefaultAsync(v => v.Id == shoe40.Id);
        Assert.NotNull(archivedShoe40);
        Assert.True(archivedShoe40!.IsDeleted);
        Assert.False(archivedShoe40.IsActive);
        Assert.NotNull(archivedShoe40.DeletedAt);
    }

    [Fact]
    public async Task PurchasesSalesReturnsBarcodeLookupAndPaymentVerification_WorkEndToEndPerVariant()
    {
        var (db, tenant, catId, supId) = CreateTestContext();
        var createHandler = CreateProductHandler(db, tenant);
        var barcodeHandler = new GetProductByBarcodeQueryHandler(
            new GenericRepository<Product>(db),
            new GenericRepository<ProductVariant>(db),
            new GenericRepository<Tenant>(db),
            tenant);
        var invSvc = CreateInventoryService(db, tenant);
        var purchaseSvc = CreatePurchaseService(db, tenant, invSvc);
        var saleSvc = CreateSaleService(db, tenant, invSvc);

        var shirt = await createHandler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Polo Shirt",
            SKU = "POLO",
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "POLO-S-RED", Barcode = "5001", Price = 600m, Cost = 350m, StockQuantity = 2, MinimumStockLevel = 4, ReorderLevel = 4, Attributes = [new() { AttributeName = "Size", Value = "S" }, new() { AttributeName = "Color", Value = "Red" }] },
                new() { SKU = "POLO-M-BLU", Barcode = "5002", Price = 650m, Cost = 370m, StockQuantity = 5, MinimumStockLevel = 4, ReorderLevel = 4, Attributes = [new() { AttributeName = "Size", Value = "M" }, new() { AttributeName = "Color", Value = "Blue" }] }
            })
        }), CancellationToken.None);

        var vRed = shirt.Variants.Single(v => v.SKU == "POLO-S-RED");
        var vBlue = shirt.Variants.Single(v => v.SKU == "POLO-M-BLU");

        // 1. Purchase BOTH variants on the same purchase order with custom purchase cost
        var po = await purchaseSvc.AddAsync(new CreatePurchaseDto
        {
            SupplierId = supId,
            Items =
            [
                new() { ProductId = shirt.Id, ProductVariantId = vRed.Id, Quantity = 10, UnitCost = 340m },
                new() { ProductId = shirt.Id, ProductVariantId = vBlue.Id, Quantity = 5, UnitCost = 360m }
            ]
        }, "manager-1");

        var completedPo = await purchaseSvc.CompleteAsync(po.Id, "manager-1");
        Assert.Equal(5200m, completedPo.TotalAmount);

        var reloadedShirt = await db.Products.AsNoTracking().FirstAsync(p => p.Id == shirt.Id);
        var reloadedRed = await db.ProductVariants.AsNoTracking().FirstAsync(v => v.Id == vRed.Id);
        var reloadedBlue = await db.ProductVariants.AsNoTracking().FirstAsync(v => v.Id == vBlue.Id);
        Assert.Equal(12, reloadedRed.StockQuantity);
        Assert.Equal(340m, reloadedRed.PurchasePrice);
        Assert.Equal(10, reloadedBlue.StockQuantity);
        Assert.Equal(22, reloadedShirt.QuantityInStock);

        // 2. Barcode lookup resolves exact matched variant
        var scanned = await barcodeHandler.Handle(new GetProductByBarcodeQuery("5002", IncludeCost: false), CancellationToken.None);
        Assert.Equal(vBlue.Id, scanned.MatchedVariantId);
        Assert.Equal("M / Blue", scanned.MatchedVariant!.Name);
        Assert.Equal(0m, scanned.MatchedVariant.Cost); // Sales role masks cost & purchase price
        Assert.Equal(0m, scanned.MatchedVariant.PurchasePrice);

        // 3. Payment verification prices from exact variant price (2 * 600 + 1 * 650 = 1850)
        var destId = Guid.NewGuid();
        db.PaymentDestinations.Add(new PaymentDestination
        {
            Id = destId,
            TenantId = tenant.TenantId,
            Name = "Main CBE",
            BankCode = "cbe",
            AccountNumber = "10001234",
            IsActive = true
        });
        await db.SaveChangesAsync();

        var chekiMock = new Mock<IChekiVerificationService>();
        chekiMock.Setup(c => c.VerifyPaymentAsync(It.IsAny<ChekiVerifyRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChekiVerifyResponse { Success = true, Verified = true, Amount = 1850m, Reference = "REF-123" });

        var verifySvc = new PaymentVerificationService(
            new GenericRepository<PaymentVerification>(db),
            new GenericRepository<PaymentDestination>(db),
            new SaleRepository(db),
            new GenericRepository<Product>(db),
            new TestUnitOfWork(db),
            chekiMock.Object,
            NullLogger<PaymentVerificationService>.Instance,
            Mock.Of<INotificationService>(),
            Mock.Of<IBackgroundTaskQueue>(),
            tenant,
            new GenericRepository<ProductVariant>(db));

        var verif = await verifySvc.VerifyCustomerPaymentAsync(new VerifyPaymentRequestDto
        {
            PaymentDestinationId = destId,
            SubmittedReference = "REF-123",
            BankCode = "cbe",
            Cart = new CreateSaleDto
            {
                PaymentMethod = "Mobile Banking",
                Items =
                [
                    new CreateSaleItemDto { ProductId = shirt.Id, ProductVariantId = vRed.Id, Quantity = 2, UnitPrice = 600m },
                    new CreateSaleItemDto { ProductId = shirt.Id, ProductVariantId = vBlue.Id, Quantity = 1, UnitPrice = 650m }
                ]
            }
        }, "cashier-1", "Cashier");

        Assert.Equal(1850m, verif.ExpectedAmount);

        // 4. Complete POS sale and verify variant stock deductions + snapshot
        var sale = await saleSvc.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 1850m,
            Items =
            [
                new CreateSaleItemDto { ProductId = shirt.Id, ProductVariantId = vRed.Id, Quantity = 2, UnitPrice = 600m },
                new CreateSaleItemDto { ProductId = shirt.Id, ProductVariantId = vBlue.Id, Quantity = 1, UnitPrice = 650m }
            ]
        }, "cashier-1", "Cashier");

        Assert.Equal(10, (await db.ProductVariants.AsNoTracking().FirstAsync(v => v.Id == vRed.Id)).StockQuantity);
        Assert.Equal(9, (await db.ProductVariants.AsNoTracking().FirstAsync(v => v.Id == vBlue.Id)).StockQuantity);
        Assert.Equal(19, (await db.Products.AsNoTracking().FirstAsync(p => p.Id == shirt.Id)).QuantityInStock);
        Assert.Contains(sale.Items, i => i.ProductVariantId == vRed.Id && i.VariantName == "S / Red" && i.SKU == "POLO-S-RED");

        // 5. Reject overselling a variant & reject selling without variantId
        await Assert.ThrowsAsync<InvalidOperationException>(() => saleSvc.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 7000m,
            Items = [new CreateSaleItemDto { ProductId = shirt.Id, ProductVariantId = vBlue.Id, Quantity = 10, UnitPrice = 650m }]
        }, "cashier-1", "Cashier"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => saleSvc.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 600m,
            Items = [new CreateSaleItemDto { ProductId = shirt.Id, ProductVariantId = null, Quantity = 1, UnitPrice = 600m }]
        }, "cashier-1", "Cashier"));

        // 6. Cancel sale restores exact variant stock (SaleReturn)
        await saleSvc.CancelSaleAsync(sale.Id, "manager-1", "Manager");
        Assert.Equal(12, (await db.ProductVariants.AsNoTracking().FirstAsync(v => v.Id == vRed.Id)).StockQuantity);
        Assert.Equal(10, (await db.ProductVariants.AsNoTracking().FirstAsync(v => v.Id == vBlue.Id)).StockQuantity);
        Assert.Equal(22, (await db.Products.AsNoTracking().FirstAsync(p => p.Id == shirt.Id)).QuantityInStock);
    }

    [Fact]
    public async Task LowStockAlerts_InventoryAdjustment_AndReports_DoNotDoubleCountVariants()
    {
        var (db, tenant, catId, supId) = CreateTestContext();
        var notificationMock = new Mock<INotificationService>();
        var sentNotifications = new List<Inventory_Management.Application.DTOs.Notification.NotificationDto>();
        notificationMock
            .Setup(n => n.SendToRolesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<Inventory_Management.Application.DTOs.Notification.NotificationDto>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<string>, Inventory_Management.Application.DTOs.Notification.NotificationDto, CancellationToken>((_, dto, _) => sentNotifications.Add(dto))
            .Returns(Task.CompletedTask);

        var createHandler = CreateProductHandler(db, tenant);
        var invSvc = CreateInventoryService(db, tenant, notificationMock.Object);
        var saleSvc = CreateSaleService(db, tenant, invSvc);
        var reportSvc = CreateReportService(db, tenant);

        // 1 simple product (stock 5, cost 100) + 1 variant product with 2 variants (stock 6 @ cost 200, stock 3 @ cost 300)
        var simple = await createHandler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Water Bottle",
            SKU = "BOT-1",
            Price = 150m,
            Cost = 100m,
            QuantityInStock = 5,
            MinimumStock = 2,
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = false
        }), CancellationToken.None);

        var tee = await createHandler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Tee",
            SKU = "TEE",
            Price = 500m,
            Cost = 200m,
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "TEE-S", Price = 400m, Cost = 200m, StockQuantity = 6, MinimumStockLevel = 4, ReorderLevel = 4, Attributes = [new() { AttributeName = "Size", Value = "S" }] },
                new() { SKU = "TEE-M", Price = 500m, Cost = 300m, StockQuantity = 3, MinimumStockLevel = 4, ReorderLevel = 4, Attributes = [new() { AttributeName = "Size", Value = "M" }] }
            })
        }), CancellationToken.None);

        var vS = tee.Variants.Single(v => v.SKU == "TEE-S");
        var vM = tee.Variants.Single(v => v.SKU == "TEE-M");

        // Adjust TEE-S down by 3 -> new stock = 3 <= min(4) -> triggers Low Stock Alert notification for variant
        await invSvc.AdjustStockAsync(tee.Id, vS.Id, -3, "Damaged samples", "admin-1");
        Assert.Contains(sentNotifications, n => n.Title == "Low Stock Alert" && n.Message.Contains("Tee (S)", StringComparison.OrdinalIgnoreCase));

        // Sell 1 of TEE-M -> stock 2
        await saleSvc.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 500m,
            Items = [new CreateSaleItemDto { ProductId = tee.Id, ProductVariantId = vM.Id, Quantity = 1, UnitPrice = 500m }]
        }, "cashier-1", "Cashier");

        // Total physical inventory now:
        // Water Bottle (simple): 5 * 100 = 500
        // Tee - S: 3 * 200 = 600
        // Tee - M: 2 * 300 = 600
        // Total units = 5 + 3 + 2 = 10 (NO double-counting of Tee parent = 5!), Total cost value = 1700.00!
        var pagedHandler = new GetPagedProductsQueryHandler(
            new GenericRepository<Product>(db),
            new GenericRepository<PurchaseItem>(db),
            new GenericRepository<ProductVariant>(db),
            new GenericRepository<Tenant>(db),
            tenant);
        var catalogPage = await pagedHandler.Handle(new GetPagedProductsQuery(new PagedRequest { Page = 1, PageSize = 10 }, IncludeCost: true), CancellationToken.None);
        Assert.Equal(1700m, catalogPage.TotalInventoryValue);

        var invReport = await reportSvc.GetInventoryAsync(new ReportFilterDto { Page = 1, PageSize = 20 });
        Assert.Equal(3, invReport.Summary.TotalProducts); // 1 simple + 2 variants (no duplicate parent row)
        Assert.Equal(10, invReport.Summary.TotalStockQuantity);
        Assert.Equal(1700m, invReport.Summary.InventoryValue);
        Assert.Equal(2, invReport.Summary.LowStockVariants);

        var perfReport = await reportSvc.GetProductsAsync(new ReportFilterDto { StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) });
        Assert.Single(perfReport.TopSellingVariants, v => v.ProductVariantId == vM.Id && v.UnitsSold == 1);

        var profitReport = await reportSvc.GetProfitAsync(new ReportFilterDto { StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) });
        Assert.Equal(500m, profitReport.TotalRevenue);
        Assert.Equal(300m, profitReport.TotalCogs); // Exact cost of TEE-M (300), not Tee parent (200)
        Assert.Equal(200m, profitReport.GrossProfit);
    }

    [Fact]
    public async Task MultiTenantIsolation_IsolatesVariantsAttributesAndAllowsSameSkuAcrossTenants()
    {
        var dbName = $"TenantVariantIsolation_{Guid.NewGuid()}";
        var tenantAId = Guid.NewGuid();
        var tenantBId = Guid.NewGuid();

        var (dbA, tenantA, catA, _) = CreateTestContext(tenantAId, dbName, seedCatalogRefs: true);
        var createA = CreateProductHandler(dbA, tenantA);
        var prodA = await createA.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Tenant A Jacket",
            SKU = "JKT-01",
            CategoryId = catA,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "SHARED-SKU-01", Price = 1000m, Cost = 600m, StockQuantity = 5, Attributes = [new() { AttributeName = "Size", Value = "L" }] }
            })
        }), CancellationToken.None);

        var (dbB, tenantB, catB, _) = CreateTestContext(tenantBId, dbName, seedCatalogRefs: true);
        var createB = CreateProductHandler(dbB, tenantB);
        var prodB = await createB.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Tenant B Jacket",
            SKU = "JKT-01",
            CategoryId = catB,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { SKU = "SHARED-SKU-01", Price = 1200m, Cost = 700m, StockQuantity = 7, Attributes = [new() { AttributeName = "Size", Value = "L" }] }
            })
        }), CancellationToken.None);

        Assert.NotEqual(prodA.Id, prodB.Id);

        // Tenant A cannot query or mutate Tenant B's variant
        var svcA = CreateVariantService(dbA, tenantA);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => svcA.GetByIdAsync(prodB.Variants.Single().Id));
        var searchA = await svcA.SearchAsync(new ProductVariantSearchFilterDto());
        Assert.Single(searchA.Items);
        Assert.Equal(prodA.Variants.Single().Id, searchA.Items[0].Id);
    }

    [Fact]
    public async Task RemoveVariants_SupportsNoHistorySalesPurchaseAndMovementHistory_WhilePreservingTransactionsAndBlockingReuse()
    {
        var (db, tenant, catId, supId) = CreateTestContext();
        var notifications = new List<Inventory_Management.Application.DTOs.Notification.NotificationDto>();
        var notificationMock = new Mock<INotificationService>();
        notificationMock
            .Setup(n => n.SendToRolesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<Inventory_Management.Application.DTOs.Notification.NotificationDto>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<string>, Inventory_Management.Application.DTOs.Notification.NotificationDto, CancellationToken>((_, dto, _) => notifications.Add(dto))
            .Returns(Task.CompletedTask);

        var createHandler = CreateProductHandler(db, tenant);
        var barcodeHandler = new GetProductByBarcodeQueryHandler(
            new GenericRepository<Product>(db),
            new GenericRepository<ProductVariant>(db),
            new GenericRepository<Tenant>(db),
            tenant);
        var variantSvc = CreateVariantService(db, tenant, notificationMock.Object);
        var invSvc = CreateInventoryService(db, tenant);
        var purchaseSvc = CreatePurchaseService(db, tenant, invSvc);
        var saleSvc = CreateSaleService(db, tenant, invSvc);
        var reportSvc = CreateReportService(db, tenant);

        var created = await createHandler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Fashion Shirt",
            SKU = "FS001",
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { Name = "S", SKU = "FS001-S", Barcode = "FS-BC-S", Price = 500m, Cost = 300m, StockQuantity = 5, Attributes = [new() { AttributeName = "Size", Value = "S" }] },
                new() { Name = "M", SKU = "FS001-M", Barcode = "FS-BC-M", Price = 520m, Cost = 310m, StockQuantity = 0, Attributes = [new() { AttributeName = "Size", Value = "M" }] },
                new() { Name = "L", SKU = "FS001-L", Barcode = "FS-BC-L", Price = 540m, Cost = 320m, StockQuantity = 0, Attributes = [new() { AttributeName = "Size", Value = "L" }] },
                new() { Name = "XL", SKU = "FS001-XL", Barcode = "FS-BC-XL", Price = 560m, Cost = 330m, StockQuantity = 0, Attributes = [new() { AttributeName = "Size", Value = "XL" }] }
            })
        }), CancellationToken.None);

        var vSales = created.Variants.Single(v => v.SKU == "FS001-S");      // will have sales history
        var vPurchase = created.Variants.Single(v => v.SKU == "FS001-M");   // will have purchase history
        var vMovement = created.Variants.Single(v => v.SKU == "FS001-L");   // will have stock movement history
        var vUnused = created.Variants.Single(v => v.SKU == "FS001-XL");    // no history at all

        // 1. Sales history on FS001-S
        var sale = await saleSvc.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 1000m,
            Items = [new CreateSaleItemDto { ProductId = created.Id, ProductVariantId = vSales.Id, Quantity = 2, UnitPrice = 500m }]
        }, "cashier-1", "Cashier");

        // 2. Purchase history on FS001-M
        var po = await purchaseSvc.AddAsync(new CreatePurchaseDto
        {
            SupplierId = supId,
            Items = [new() { ProductId = created.Id, ProductVariantId = vPurchase.Id, Quantity = 4, UnitCost = 305m }]
        }, "manager-1");
        await purchaseSvc.CompleteAsync(po.Id, "manager-1");

        // 3. Stock movement adjustment on FS001-L
        await invSvc.AdjustStockAsync(created.Id, vMovement.Id, 6, "Count correction", "manager-1");

        var filter = new ReportFilterDto { StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) };
        var baselineSalesReport = await reportSvc.GetSalesAsync(filter);
        var baselinePurchaseReport = await reportSvc.GetPurchasesAsync(filter);
        var baselineProfitReport = await reportSvc.GetProfitAsync(filter);
        var baselineProductPerf = await reportSvc.GetProductsAsync(filter);

        // Remove variant with NO transaction history -> permanently deleted
        var resUnused = await variantSvc.DeleteVariantAsync(vUnused.Id, "admin@test.et");
        Assert.True(resUnused.PermanentlyDeleted);
        Assert.False(resUnused.SoftDeleted);
        Assert.Null(await db.ProductVariants.IgnoreQueryFilters().FirstOrDefaultAsync(v => v.Id == vUnused.Id));

        // Remove variants WITH sales, purchase, and stock movement history -> soft-deleted/archived
        var resSales = await variantSvc.DeleteVariantAsync(vSales.Id, "admin@test.et");
        var resPurchase = await variantSvc.DeleteVariantAsync(vPurchase.Id, "admin@test.et");
        var resMovement = await variantSvc.DeleteVariantAsync(vMovement.Id, "admin@test.et");

        Assert.All([resSales, resPurchase, resMovement], r =>
        {
            Assert.True(r.SoftDeleted);
            Assert.False(r.PermanentlyDeleted);
        });

        // Verify archived flags & preserved rows
        foreach (var archivedId in new[] { vSales.Id, vPurchase.Id, vMovement.Id })
        {
            var archived = await db.ProductVariants.IgnoreQueryFilters().FirstOrDefaultAsync(v => v.Id == archivedId);
            Assert.NotNull(archived);
            Assert.True(archived!.IsDeleted);
            Assert.False(archived.IsActive);
            Assert.NotNull(archived.DeletedAt);
        }

        // Verify audit trail notifications were emitted
        Assert.Contains(notifications, n => n.Title == "Variant Deleted" && n.Message.Contains("FS001-XL"));
        Assert.Contains(notifications, n => n.Title == "Variant Archived" && n.Message.Contains("FS001-S"));

        // Removed variants cannot be selected for new sales, purchases, adjustments, or barcode lookup
        await Assert.ThrowsAsync<KeyNotFoundException>(() => barcodeHandler.Handle(new GetProductByBarcodeQuery("FS-BC-S"), CancellationToken.None));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => variantSvc.GetByIdAsync(vSales.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => saleSvc.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 500m,
            Items = [new CreateSaleItemDto { ProductId = created.Id, ProductVariantId = vSales.Id, Quantity = 1, UnitPrice = 500m }]
        }, "cashier-1", "Cashier"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => purchaseSvc.AddAsync(new CreatePurchaseDto
        {
            SupplierId = supId,
            Items = [new() { ProductId = created.Id, ProductVariantId = vPurchase.Id, Quantity = 1, UnitCost = 300m }]
        }, "manager-1"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => invSvc.AdjustStockAsync(created.Id, vMovement.Id, 1, "Should fail", "admin-1"));

        // Historical transactions remain readable with exact variant name, SKU, price/cost
        var loadedSale = await saleSvc.GetByIdAsync(sale.Id);
        var saleLine = Assert.Single(loadedSale.Items);
        Assert.Equal("S", saleLine.VariantName);
        Assert.Equal("FS001-S", saleLine.SKU);
        Assert.Equal(500m, saleLine.UnitPrice);

        var loadedPo = await purchaseSvc.GetByIdAsync(po.Id);
        var poLine = Assert.Single(loadedPo.Items);
        Assert.Equal("M", poLine.VariantName);
        Assert.Equal("FS001-M", poLine.SKU);
        Assert.Equal(305m, poLine.UnitCost);

        var movements = await reportSvc.GetStockMovementsAsync(filter);
        Assert.Contains(movements.Table.Items, m => m.SKU == "FS001-L" && m.VariantName == "L" && m.QuantityChange == 6);

        // Financial reports remain unchanged
        var afterSalesReport = await reportSvc.GetSalesAsync(filter);
        var afterPurchaseReport = await reportSvc.GetPurchasesAsync(filter);
        var afterProfitReport = await reportSvc.GetProfitAsync(filter);
        var afterProductPerf = await reportSvc.GetProductsAsync(filter);

        Assert.Equal(baselineSalesReport.Summary.TotalSalesAmount, afterSalesReport.Summary.TotalSalesAmount);
        Assert.Equal(baselinePurchaseReport.Summary.TotalPurchaseAmount, afterPurchaseReport.Summary.TotalPurchaseAmount);
        Assert.Equal(baselineProfitReport.TotalRevenue, afterProfitReport.TotalRevenue);
        Assert.Equal(baselineProfitReport.TotalCogs, afterProfitReport.TotalCogs);
        Assert.Equal(baselineProfitReport.GrossProfit, afterProfitReport.GrossProfit);
        Assert.Equal(
            baselineProductPerf.TopSellingVariants.First(v => v.SKU == "FS001-S").UnitsSold,
            afterProductPerf.TopSellingVariants.First(v => v.SKU == "FS001-S").UnitsSold);

        // Historical sales return & purchase reversal still succeed safely against archived variants
        await saleSvc.CancelSaleAsync(sale.Id, "manager-1", "Manager");
        var cancelledSale = await saleSvc.GetByIdAsync(sale.Id);
        Assert.Equal("Cancelled", cancelledSale.Status);
    }

    [Fact]
    public async Task DisableVariantsOnEdit_ArchivesVariantWithHistoryAndPreservesReports()
    {
        var (db, tenant, catId, supId) = CreateTestContext();
        var notifications = new List<Inventory_Management.Application.DTOs.Notification.NotificationDto>();
        var notificationMock = new Mock<INotificationService>();
        notificationMock
            .Setup(n => n.SendToRolesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<Inventory_Management.Application.DTOs.Notification.NotificationDto>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<string>, Inventory_Management.Application.DTOs.Notification.NotificationDto, CancellationToken>((_, dto, _) => notifications.Add(dto))
            .Returns(Task.CompletedTask);

        var variantSvc = CreateVariantService(db, tenant, notificationMock.Object);
        var createHandler = CreateProductHandler(db, tenant);
        var updateHandler = new UpdateProductCommandHandler(
            new GenericRepository<Product>(db),
            new GenericRepository<BottleType>(db),
            new TestUnitOfWork(db),
            Mock.Of<IFileStorageService>(),
            new GenericRepository<Category>(db),
            new GenericRepository<Supplier>(db),
            Mock.Of<INotificationService>(),
            Mock.Of<IBackgroundTaskQueue>(),
            tenant,
            variantSvc,
            new GenericRepository<ProductVariant>(db));
        var invSvc = CreateInventoryService(db, tenant);
        var saleSvc = CreateSaleService(db, tenant, invSvc);
        var reportSvc = CreateReportService(db, tenant);

        var prod = await createHandler.Handle(new CreateProductCommand(new CreateProductDto
        {
            Name = "Polo Shirt",
            SKU = "FS001",
            Price = 500m,
            Cost = 200m,
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = true,
            VariantsJson = JsonSerializer.Serialize(new List<UpsertProductVariantItemDto>
            {
                new() { Name = "S", SKU = "FS001-S", Price = 500m, Cost = 250m, StockQuantity = 10, Attributes = [new() { AttributeName = "Size", Value = "S" }] },
                new() { Name = "M", SKU = "FS001-M", Price = 500m, Cost = 250m, StockQuantity = 0, Attributes = [new() { AttributeName = "Size", Value = "M" }] }
            })
        }), CancellationToken.None);

        var varS = prod.Variants.Single(v => v.SKU == "FS001-S");
        var varM = prod.Variants.Single(v => v.SKU == "FS001-M");

        // Record sale against 'S' (FS001-S)
        await saleSvc.CreateSaleAsync(new CreateSaleDto
        {
            PaymentMethod = "Cash",
            AmountReceived = 1000m,
            Items = [new CreateSaleItemDto { ProductId = prod.Id, ProductVariantId = varS.Id, Quantity = 2, UnitPrice = 500m }]
        }, "cashier-1", "Cashier");

        var filter = new ReportFilterDto { StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) };
        var profitBefore = await reportSvc.GetProfitAsync(filter);

        // User disables variants on product edit (previously threw "Cannot disable variants because variant 'S' (FS001-S) has transaction history.")
        var updated = await updateHandler.Handle(new UpdateProductCommand(new UpdateProductDto
        {
            Id = prod.Id,
            Name = "Polo Shirt",
            SKU = "FS001",
            Price = 500m,
            Cost = 250m,
            CategoryId = catId,
            SupplierId = supId,
            HasVariants = false,
            IsActive = true,
            VariantsJson = "[]"
        }, "manager@test.et"), CancellationToken.None);

        Assert.False(updated.HasVariants);
        Assert.Empty(updated.Variants);
        Assert.Equal(8, updated.QuantityInStock); // Existing remaining stock preserved on simple product

        // FS001-S (with history) is archived/soft-deleted; FS001-M (no history) is permanently deleted
        var archivedS = await db.ProductVariants.IgnoreQueryFilters().FirstOrDefaultAsync(v => v.Id == varS.Id);
        Assert.NotNull(archivedS);
        Assert.True(archivedS!.IsDeleted);
        Assert.False(archivedS.IsActive);
        Assert.Null(await db.ProductVariants.IgnoreQueryFilters().FirstOrDefaultAsync(v => v.Id == varM.Id));

        // Financial reports preserve archived variant's exact cost (250 * 2 = 500 COGS)
        var profitAfter = await reportSvc.GetProfitAsync(filter);
        Assert.Equal(profitBefore.TotalRevenue, profitAfter.TotalRevenue);
        Assert.Equal(profitBefore.TotalCogs, profitAfter.TotalCogs);
        Assert.Equal(profitBefore.GrossProfit, profitAfter.GrossProfit);

        Assert.Contains(notifications, n => n.Title == "Product Variants Removed" && n.Message.Contains("FS001-S") && n.Message.Contains("FS001-M"));
    }
}
