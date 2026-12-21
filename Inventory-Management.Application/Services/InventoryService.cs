using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Inventory;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

public class InventoryService : IInventoryService
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;
    private readonly IGenericRepository<InventoryTransaction> _transactionRepository;
    private readonly IGenericRepository<Tenant> _tenantRepository;
    private readonly ICurrentTenant _currentTenant;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IBackgroundTaskQueue _taskQueue;
    private readonly IGenericRepository<StockBatch>? _stockBatchRepository;
    private readonly IGenericRepository<StockBatchAllocation>? _stockBatchAllocationRepository;
    private readonly IGenericRepository<PurchaseItem>? _purchaseItemRepository;
    private readonly IBottleInventorySyncService? _bottleSyncService;
    private readonly IGenericRepository<BottleInventory>? _bottleInventoryRepository;

    public InventoryService(
        IGenericRepository<Product> productRepository,
        IGenericRepository<InventoryTransaction> transactionRepository,
        IGenericRepository<Tenant> tenantRepository,
        ICurrentTenant currentTenant,
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IBackgroundTaskQueue taskQueue,
        IGenericRepository<ProductVariant>? variantRepository = null,
        IGenericRepository<StockBatch>? stockBatchRepository = null,
        IGenericRepository<StockBatchAllocation>? stockBatchAllocationRepository = null,
        IGenericRepository<PurchaseItem>? purchaseItemRepository = null,
        IBottleInventorySyncService? bottleSyncService = null,
        IGenericRepository<BottleInventory>? bottleInventoryRepository = null)
    {
        _productRepository = productRepository;
        _transactionRepository = transactionRepository;
        _tenantRepository = tenantRepository;
        _currentTenant = currentTenant;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _variantRepository = variantRepository;
        _stockBatchRepository = stockBatchRepository;
        _stockBatchAllocationRepository = stockBatchAllocationRepository;
        _purchaseItemRepository = purchaseItemRepository;
        _bottleSyncService = bottleSyncService;
        _bottleInventoryRepository = bottleInventoryRepository;
    }

    public Task IncreaseStockAsync(
        Guid productId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy)
        => IncreaseStockAsync(productId, null, quantity, type, referenceId, referenceType, notes, createdBy);

    public async Task IncreaseStockAsync(
        Guid productId,
        Guid? productVariantId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity to increase must be greater than zero.");

        await ApplyAsync(productId, productVariantId, quantity, type, referenceId, referenceType, notes, createdBy);
    }

    public Task DecreaseStockAsync(
        Guid productId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy)
        => DecreaseStockAsync(productId, null, quantity, type, referenceId, referenceType, notes, createdBy);

    public async Task DecreaseStockAsync(
        Guid productId,
        Guid? productVariantId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity to decrease must be greater than zero.");

        await ApplyAsync(productId, productVariantId, -quantity, type, referenceId, referenceType, notes, createdBy);
    }

    public Task<Guid> ApplyStockChangeAsync(
        Guid productId,
        Guid? productVariantId,
        int delta,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy,
        decimal? unitCost = null,
        decimal? totalCost = null,
        Guid? stockBatchId = null,
        string? idempotencyKey = null)
    {
        if (delta == 0)
            throw new ArgumentException("Stock change quantity cannot be zero.");

        return ApplyAsync(
            productId,
            productVariantId,
            delta,
            type,
            referenceId,
            referenceType,
            notes,
            createdBy,
            unitCost,
            totalCost,
            stockBatchId,
            idempotencyKey);
    }

    public Task AdjustStockAsync(Guid productId, int delta, string? notes, string? createdBy)
        => AdjustStockAsync(productId, null, delta, notes, createdBy, null, null, null, null);

    public Task AdjustStockAsync(Guid productId, Guid? productVariantId, int delta, string? notes, string? createdBy)
        => AdjustStockAsync(productId, productVariantId, delta, notes, createdBy, null, null, null, null);

    public async Task AdjustStockAsync(
        Guid productId,
        Guid? productVariantId,
        int delta,
        string? notes,
        string? createdBy,
        decimal? unitCost,
        Guid? stockBatchId = null,
        string? batchNumber = null,
        string? idempotencyKey = null)
    {
        if (delta == 0)
            throw new ArgumentException("Adjustment quantity cannot be zero.");

        if (unitCost.HasValue && unitCost.Value < 0)
            throw new ArgumentException("Unit cost cannot be negative.");

        var normalizedKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (normalizedKey != null && normalizedKey.Length > 128)
            normalizedKey = normalizedKey[..128];

        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async () =>
            {
                if (normalizedKey != null)
                {
                    var exists = await _transactionRepository.Query()
                        .AsNoTracking()
                        .AnyAsync(t => t.IdempotencyKey == normalizedKey);
                    if (exists)
                        return;
                }

            var product = await _productRepository.GetByIdAsync(productId)
                ?? throw new KeyNotFoundException($"Product with ID {productId} was not found.");

            ProductVariant? variant = null;
            if (productVariantId.HasValue && productVariantId.Value != Guid.Empty && product.HasVariants && _variantRepository != null)
            {
                variant = await _variantRepository.GetByIdAsync(productVariantId.Value);
            }

            var defaultCost = variant != null
                ? StockBatchHelper.GetDefaultVariantCost(variant, product)
                : product.Cost;

            decimal? resolvedUnitCost = null;
            decimal? resolvedTotalCost = null;
            Guid? resolvedBatchId = null;

            if (delta > 0)
            {
                var costPerUnit = Math.Round(unitCost ?? defaultCost, 2);
                if (costPerUnit < 0)
                    throw new ArgumentException("Unit cost cannot be negative.");

                resolvedUnitCost = costPerUnit;
                resolvedTotalCost = Math.Round(delta * costPerUnit, 2);

                if (_stockBatchRepository != null)
                {
                    var now = DateTime.UtcNow;
                    var effectiveBatchNo = string.IsNullOrWhiteSpace(batchNumber)
                        ? $"ADJ-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}"
                        : batchNumber.Trim();

                    var batch = await StockBatchHelper.CreateBatchAsync(
                        _stockBatchRepository,
                        _currentTenant?.TenantId ?? product.TenantId,
                        product.Id,
                        productVariantId.HasValue && productVariantId.Value != Guid.Empty ? productVariantId : null,
                        delta,
                        costPerUnit,
                        StockBatchSourceType.Adjustment,
                        effectiveBatchNo,
                        now,
                        notes: notes,
                        createdBy: createdBy);

                    resolvedBatchId = batch.Id;
                }

                var txId = await ApplyAsync(
                    productId,
                    productVariantId,
                    delta,
                    InventoryTransactionType.Adjustment,
                    null,
                    "Adjustment",
                    notes,
                    createdBy,
                    resolvedUnitCost,
                    resolvedTotalCost,
                    resolvedBatchId,
                    normalizedKey);

                if (_bottleSyncService != null)
                {
                    await _bottleSyncService.ApplyInventoryStockDeltaAsync(
                        product,
                        delta,
                        referenceType: "StockAdjustment",
                        referenceId: txId != Guid.Empty ? txId : null,
                        notes: notes ?? $"Manual stock adjustment (+{delta}) for {product.Name}",
                        createdBy: createdBy,
                        idempotencyKey: normalizedKey != null ? $"stock:{normalizedKey}" : null);
                }
            }
            else
            {
                var absQty = Math.Abs(delta);
                var txId = await ApplyAsync(
                    productId,
                    productVariantId,
                    delta,
                    InventoryTransactionType.Adjustment,
                    null,
                    "Adjustment",
                    notes,
                    createdBy,
                    idempotencyKey: normalizedKey);

                if (_bottleSyncService != null)
                {
                    await _bottleSyncService.ApplyInventoryStockDeltaAsync(
                        product,
                        delta,
                        referenceType: "StockAdjustment",
                        referenceId: txId != Guid.Empty ? txId : null,
                        notes: notes ?? $"Manual stock adjustment ({delta}) for {product.Name}",
                        createdBy: createdBy,
                        idempotencyKey: normalizedKey != null ? $"stock:{normalizedKey}" : null);
                }

                if (_stockBatchRepository != null && _stockBatchAllocationRepository != null)
                {
                    var consumed = await StockBatchHelper.ConsumeBatchesFifoAsync(
                        _stockBatchRepository,
                        _stockBatchAllocationRepository,
                        _currentTenant?.TenantId ?? product.TenantId,
                        product.Id,
                        productVariantId.HasValue && productVariantId.Value != Guid.Empty ? productVariantId : null,
                        absQty,
                        defaultCost,
                        StockBatchAllocationType.AdjustmentOut,
                        inventoryTransactionId: txId,
                        preferredBatchId: stockBatchId);

                    var tx = await _transactionRepository.GetByIdAsync(txId);
                    if (tx != null)
                    {
                        tx.UnitCost = consumed.UnitCost;
                        tx.TotalCost = consumed.TotalCost;
                        tx.StockBatchId = consumed.SingleBatchId;
                    }
                }
            }

                await _unitOfWork.SaveChangesAsync();
            });
        }
        catch (DbUpdateException) when (normalizedKey != null)
        {
            var exists = await _transactionRepository.Query()
                .AsNoTracking()
                .AnyAsync(t => t.IdempotencyKey == normalizedKey);
            if (!exists)
                throw;
        }
    }

    public async Task<PagedResponse<InventoryTransactionDto>> GetTransactionsAsync(InventoryTransactionFilterDto filter)
    {
        var page = Math.Max(1, filter.PageIndex);
        var pageSize = Math.Clamp(filter.PageSize <= 0 ? 20 : filter.PageSize, 1, 100);

        var query = _transactionRepository.Query()
            .AsNoTracking()
            .Include(t => t.Product)
            .Include(t => t.ProductVariant)
            .Include(t => t.StockBatch)
            .AsQueryable();

        if (filter.ProductId.HasValue && filter.ProductId != Guid.Empty)
            query = query.Where(t => t.ProductId == filter.ProductId.Value);

        if (filter.ProductVariantId.HasValue && filter.ProductVariantId != Guid.Empty)
            query = query.Where(t => t.ProductVariantId == filter.ProductVariantId.Value);

        if (!string.IsNullOrWhiteSpace(filter.Type)
            && Enum.TryParse<InventoryTransactionType>(filter.Type, true, out var type))
        {
            query = query.Where(t => t.Type == type);
        }

        var (startUtc, endUtc) = DateRangeHelper.ResolveDateRange(filter.DateRange, filter.StartDate, filter.EndDate);

        if (startUtc.HasValue)
        {
            query = query.Where(t => t.CreatedAt >= startUtc.Value);
        }

        if (endUtc.HasValue)
        {
            query = query.Where(t => t.CreatedAt <= endUtc.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
        {
            var term = filter.SearchTerm.Trim().ToLower();
            query = query.Where(t =>
                (t.Product != null && (t.Product.Name.ToLower().Contains(term) || t.Product.SKU.ToLower().Contains(term)))
                || (t.VariantName != null && t.VariantName.ToLower().Contains(term))
                || (t.VariantSKU != null && t.VariantSKU.ToLower().Contains(term))
                || (t.StockBatch != null && t.StockBatch.BatchNumber.ToLower().Contains(term))
                || (t.Notes != null && t.Notes.ToLower().Contains(term))
                || (t.ReferenceType != null && t.ReferenceType.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResponse<InventoryTransactionDto>
        {
            Items = items.Select(MapTransaction).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<ProductStockDto> GetProductStockAsync(Guid productId)
    {
        var product = await _productRepository.GetByIdAsync(productId)
            ?? throw new KeyNotFoundException($"Product with ID {productId} was not found.");

        int tenantThreshold = 10;
        if (_currentTenant?.TenantId.HasValue == true)
        {
            var tenant = await _tenantRepository.GetByIdAsync(_currentTenant.TenantId.Value);
            if (tenant != null)
                tenantThreshold = tenant.LowStockThreshold;
        }

        var variants = _variantRepository != null
            ? await _variantRepository.Query()
                .AsNoTracking()
                .Where(v => v.ProductId == productId && !v.IsDeleted)
                .OrderByDescending(v => v.IsActive)
                .ThenBy(v => v.Name)
                .ToListAsync()
            : [];

        var recent = await _transactionRepository.Query()
            .AsNoTracking()
            .Include(t => t.Product)
            .Include(t => t.ProductVariant)
            .Include(t => t.StockBatch)
            .Where(t => t.ProductId == productId)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Take(10)
            .ToListAsync();

        var openBatchEntities = _stockBatchRepository != null
            ? await _stockBatchRepository.Query()
                .AsNoTracking()
                .Include(sb => sb.Product)
                .Include(sb => sb.ProductVariant)
                .Include(sb => sb.PurchaseItem)
                    .ThenInclude(pi => pi!.Purchase)
                .Where(sb => sb.ProductId == productId && sb.RemainingQuantity > 0)
                .OrderBy(sb => sb.ReceivedAt)
                .ThenBy(sb => sb.CreatedAt)
                .ToListAsync()
            : [];

        var batchLookup = await InventoryValuationHelper.GetStockBatchTotalsAsync(_stockBatchRepository);
        var simplePurchaseCosts = await InventoryValuationHelper.GetPurchaseUnitCostsAsync(_purchaseItemRepository);
        var variantPurchaseCosts = await InventoryValuationHelper.GetVariantPurchaseUnitCostsAsync(_purchaseItemRepository);

        decimal productAvgCost;
        decimal productInvValue;
        var variantItems = new List<VariantStockItemDto>();

        if (product.HasVariants)
        {
            decimal totalValue = 0m;
            int totalQty = 0;

            foreach (var v in variants)
            {
                var fallback = variantPurchaseCosts.GetValueOrDefault(v.Id, StockBatchHelper.GetDefaultVariantCost(v, product));
                InventoryValuationHelper.BatchTotals? bt = null;
                batchLookup.Variants.TryGetValue(v.Id, out bt);
                var (unitCost, invValue) = InventoryValuationHelper.ResolveRowValuation(v.StockQuantity, fallback, bt);

                totalValue += invValue;
                totalQty += v.StockQuantity;

                variantItems.Add(new VariantStockItemDto
                {
                    VariantId = v.Id,
                    VariantName = v.Name,
                    SKU = v.SKU,
                    Barcode = v.Barcode,
                    StockQuantity = v.StockQuantity,
                    MinimumStockLevel = v.MinimumStockLevel,
                    MaximumStockLevel = v.MaximumStockLevel,
                    ReorderLevel = v.ReorderLevel,
                    IsActive = v.IsActive,
                    IsLowStock = ProductDtoMapper.IsVariantLowStock(v, tenantThreshold),
                    DefaultCost = v.Cost,
                    PurchasePrice = v.PurchasePrice,
                    AverageUnitCost = unitCost,
                    InventoryValue = invValue
                });
            }

            productInvValue = Math.Round(totalValue, 2);
            productAvgCost = totalQty > 0 ? Math.Round(productInvValue / totalQty, 2) : product.Cost;
        }
        else
        {
            var fallback = simplePurchaseCosts.GetValueOrDefault(product.Id, product.Cost);
            InventoryValuationHelper.BatchTotals? bt = null;
            batchLookup.Simple.TryGetValue(product.Id, out bt);
            (productAvgCost, productInvValue) = InventoryValuationHelper.ResolveRowValuation(product.QuantityInStock, fallback, bt);
        }

        BottleInventory? bottleInv = null;
        if (product.IsReturnable && product.BottleTypeId.HasValue && _bottleInventoryRepository != null)
        {
            bottleInv = await _bottleInventoryRepository.Query()
                .AsNoTracking()
                .Include(bi => bi.BottleType)
                .FirstOrDefaultAsync(bi => bi.BottleTypeId == product.BottleTypeId.Value);
        }

        return new ProductStockDto
        {
            ProductId = product.Id,
            ProductName = product.Name,
            SKU = product.SKU,
            HasVariants = product.HasVariants,
            QuantityInStock = product.HasVariants ? variants.Sum(v => v.StockQuantity) : product.QuantityInStock,
            MinimumStock = product.MinimumStock,
            DefaultCost = product.Cost,
            AverageUnitCost = productAvgCost,
            InventoryValue = productInvValue,
            IsReturnable = product.IsReturnable,
            BottleTypeId = product.BottleTypeId,
            BottleTypeName = bottleInv?.BottleType?.Name,
            FullBottles = bottleInv?.FullBottles,
            EmptyBottles = bottleInv?.EmptyBottles,
            Variants = variantItems,
            OpenBatches = openBatchEntities.Select(MapBatch).ToList(),
            RecentTransactions = recent.Select(MapTransaction).ToList()
        };
    }

    public async Task<PagedResponse<StockBatchDto>> GetBatchesAsync(StockBatchFilterDto filter)
    {
        var page = Math.Max(1, filter.PageIndex);
        var pageSize = Math.Clamp(filter.PageSize <= 0 ? 20 : filter.PageSize, 1, 200);

        if (_stockBatchRepository == null)
        {
            return new PagedResponse<StockBatchDto>
            {
                Items = [],
                TotalCount = 0,
                Page = page,
                PageSize = pageSize
            };
        }

        var query = _stockBatchRepository.Query()
            .AsNoTracking()
            .Include(sb => sb.Product)
            .Include(sb => sb.ProductVariant)
            .Include(sb => sb.PurchaseItem)
                .ThenInclude(pi => pi!.Purchase)
            .AsQueryable();

        if (!filter.IncludeDepleted)
            query = query.Where(sb => sb.RemainingQuantity > 0);

        if (filter.ProductId.HasValue && filter.ProductId.Value != Guid.Empty)
            query = query.Where(sb => sb.ProductId == filter.ProductId.Value);

        if (filter.ProductVariantId.HasValue && filter.ProductVariantId.Value != Guid.Empty)
            query = query.Where(sb => sb.ProductVariantId == filter.ProductVariantId.Value);

        if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
        {
            var term = filter.SearchTerm.Trim().ToLower();
            query = query.Where(sb =>
                sb.BatchNumber.ToLower().Contains(term)
                || (sb.Product != null && (sb.Product.Name.ToLower().Contains(term) || sb.Product.SKU.ToLower().Contains(term)))
                || (sb.ProductVariant != null && (sb.ProductVariant.Name.ToLower().Contains(term) || sb.ProductVariant.SKU.ToLower().Contains(term)))
                || (sb.PurchaseItem != null && sb.PurchaseItem.Purchase != null && sb.PurchaseItem.Purchase.PurchaseNumber.ToLower().Contains(term))
                || (sb.Notes != null && sb.Notes.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderBy(sb => sb.ReceivedAt)
            .ThenBy(sb => sb.CreatedAt)
            .ThenBy(sb => sb.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResponse<StockBatchDto>
        {
            Items = items.Select(MapBatch).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<ProductStockBatchesSummaryDto> GetProductBatchesAsync(
        Guid productId,
        Guid? productVariantId = null,
        bool includeDepleted = false)
    {
        var product = await _productRepository.GetByIdAsync(productId)
            ?? throw new KeyNotFoundException($"Product with ID {productId} was not found.");

        ProductVariant? variant = null;
        if (productVariantId.HasValue && productVariantId.Value != Guid.Empty && _variantRepository != null)
        {
            variant = await _variantRepository.Query()
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.Id == productVariantId.Value && v.ProductId == productId);
        }

        List<StockBatch> batches = [];
        if (_stockBatchRepository != null)
        {
            var query = _stockBatchRepository.Query()
                .AsNoTracking()
                .Include(sb => sb.Product)
                .Include(sb => sb.ProductVariant)
                .Include(sb => sb.PurchaseItem)
                    .ThenInclude(pi => pi!.Purchase)
                .Where(sb => sb.ProductId == productId);

            if (productVariantId.HasValue && productVariantId.Value != Guid.Empty)
                query = query.Where(sb => sb.ProductVariantId == productVariantId.Value);

            if (!includeDepleted)
                query = query.Where(sb => sb.RemainingQuantity > 0);

            batches = await query
                .OrderBy(sb => sb.ReceivedAt)
                .ThenBy(sb => sb.CreatedAt)
                .ThenBy(sb => sb.Id)
                .ToListAsync();
        }

        var openBatches = batches.Where(b => b.RemainingQuantity > 0).ToList();
        var totalQty = openBatches.Sum(b => b.RemainingQuantity);
        var totalValue = Math.Round(openBatches.Sum(b => b.RemainingQuantity * b.UnitCost), 2);
        var defaultCost = variant != null
            ? StockBatchHelper.GetDefaultVariantCost(variant, product)
            : product.Cost;
        var avgCost = totalQty > 0 ? Math.Round(totalValue / totalQty, 2) : defaultCost;

        return new ProductStockBatchesSummaryDto
        {
            ProductId = product.Id,
            ProductName = product.Name,
            ProductVariantId = variant?.Id,
            VariantName = variant?.Name,
            SKU = variant?.SKU ?? product.SKU,
            DefaultCost = defaultCost,
            TotalQuantity = totalQty,
            TotalValue = totalValue,
            AverageUnitCost = avgCost,
            Batches = batches.Select(MapBatch).ToList()
        };
    }

    private async Task<Guid> ApplyAsync(
        Guid productId,
        Guid? productVariantId,
        int delta,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy,
        decimal? unitCost = null,
        decimal? totalCost = null,
        Guid? stockBatchId = null,
        string? idempotencyKey = null)
    {
        var product = await _productRepository.GetByIdAsync(productId)
            ?? throw new KeyNotFoundException($"Product with ID {productId} was not found.");

        int tenantThreshold = 10;
        if (_currentTenant?.TenantId.HasValue == true)
        {
            var tenant = await _tenantRepository.GetByIdAsync(_currentTenant.TenantId.Value);
            if (tenant != null)
                tenantThreshold = tenant.LowStockThreshold;
        }

        int previous;
        int next;
        int threshold;
        string displayName;
        string? variantName = null;
        string? variantSku = null;
        Guid? resolvedVariantId = null;

        bool isReversal = type == InventoryTransactionType.SaleReturn
            || type == InventoryTransactionType.PurchaseReversal;

        if (productVariantId.HasValue && productVariantId.Value != Guid.Empty && (product.HasVariants || isReversal))
        {
            if (_variantRepository == null)
            {
                throw new InvalidOperationException("Variant repository is not configured.");
            }

            var productVariants = await _variantRepository.Query()
                .Where(v => v.ProductId == product.Id && !v.IsDeleted)
                .ToListAsync();

            var variant = productVariants.FirstOrDefault(v => v.Id == productVariantId.Value);
            if (variant == null && isReversal)
            {
                var tenantId = _currentTenant?.TenantId ?? product.TenantId;
                variant = await _variantRepository.Query()
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(v =>
                        v.Id == productVariantId.Value
                        && v.ProductId == product.Id
                        && (!tenantId.HasValue || v.TenantId == tenantId));
            }

            if (variant == null)
            {
                throw new KeyNotFoundException($"Variant with ID {productVariantId} was not found for product '{product.Name}'.");
            }

            previous = variant.StockQuantity;
            next = previous + delta;

            if (next < 0)
            {
                throw new InvalidOperationException(
                    $"Insufficient stock for variant '{product.Name} - {variant.Name}' ({variant.SKU}). Available: {previous}, requested change: {delta}.");
            }

            variant.StockQuantity = next;
            variant.UpdatedAt = DateTime.UtcNow;
            await _variantRepository.UpdateAsync(variant);

            if (product.HasVariants)
            {
                product.QuantityInStock = productVariants.Where(v => !v.IsDeleted).Sum(v => v.StockQuantity);
            }
            else
            {
                product.QuantityInStock = Math.Max(0, product.QuantityInStock + delta);
            }

            product.UpdatedAt = DateTime.UtcNow;
            await _productRepository.UpdateAsync(product);

            resolvedVariantId = variant.Id;
            variantName = variant.Name;
            variantSku = variant.SKU;
            displayName = $"{product.Name} ({variant.Name})";
            threshold = ProductDtoMapper.GetEffectiveLowStockThreshold(variant, tenantThreshold);
        }
        else if (product.HasVariants)
        {
            throw new InvalidOperationException(
                $"Product '{product.Name}' uses variants. Please specify a product variant.");
        }
        else
        {
            if (productVariantId.HasValue && productVariantId.Value != Guid.Empty)
            {
                throw new InvalidOperationException(
                    $"Product '{product.Name}' is a simple product and does not accept variant adjustments.");
            }

            previous = product.QuantityInStock;
            next = previous + delta;

            if (next < 0)
            {
                throw new InvalidOperationException(
                    $"Insufficient stock for product '{product.Name}'. Available: {previous}, requested change: {delta}.");
            }

            product.QuantityInStock = next;
            product.UpdatedAt = DateTime.UtcNow;
            await _productRepository.UpdateAsync(product);

            displayName = product.Name;
            threshold = product.MinimumStock > 0 ? product.MinimumStock : tenantThreshold;
        }

        var txId = Guid.NewGuid();
        await _transactionRepository.AddAsync(new InventoryTransaction
        {
            Id = txId,
            TenantId = _currentTenant?.TenantId ?? product.TenantId,
            ProductId = product.Id,
            ProductVariantId = resolvedVariantId,
            VariantName = variantName,
            VariantSKU = variantSku,
            Type = type,
            Quantity = delta,
            PreviousQuantity = previous,
            NewQuantity = next,
            UnitCost = unitCost.HasValue ? Math.Round(unitCost.Value, 2) : null,
            TotalCost = totalCost.HasValue ? Math.Round(totalCost.Value, 2) : null,
            StockBatchId = stockBatchId,
            ReferenceId = referenceId,
            ReferenceType = referenceType,
            Notes = notes,
            IdempotencyKey = idempotencyKey,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = createdBy
        });

        bool becameLowStock = previous > threshold && next <= threshold && next > 0;
        bool becameOutOfStock = previous > 0 && next == 0;

        if (previous <= threshold && previous > 0 && next == 0)
        {
            becameOutOfStock = true;
            becameLowStock = false;
        }

        if (becameOutOfStock)
        {
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                _currentTenant?.TenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "Out of Stock",
                    Message = $"{displayName} is currently out of stock.",
                    Type = "danger",
                    Icon = "error_outline",
                    RelatedEntityId = product.Id,
                    RelatedEntityType = "Product",
                    Link = $"/products/{product.Id}"
                });
        }
        else if (becameLowStock)
        {
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                _currentTenant?.TenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "Low Stock Alert",
                    Message = $"{displayName} is running low. Current stock: {next}.",
                    Type = "warning",
                    Icon = "warning_amber",
                    RelatedEntityId = product.Id,
                    RelatedEntityType = "Product",
                    Link = $"/products/{product.Id}"
                });
        }
        else if (previous <= threshold && next > threshold)
        {
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                _currentTenant?.TenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "Inventory Updated",
                    Message = $"{displayName} stock replenished to {next} unit(s).",
                    Type = "info",
                    Icon = "inventory_2",
                    RelatedEntityId = product.Id,
                    RelatedEntityType = "Product",
                    Link = $"/products/{product.Id}"
                });
        }

        if (type == InventoryTransactionType.Adjustment && !becameOutOfStock && !becameLowStock)
        {
            var signedDelta = delta > 0 ? $"+{delta}" : delta.ToString();
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                _currentTenant?.TenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "Stock Adjusted",
                    Message = $"{displayName} stock adjusted by {signedDelta} (new stock: {next}).",
                    Type = "info",
                    Icon = "inventory_2",
                    RelatedEntityId = product.Id,
                    RelatedEntityType = "Product",
                    Link = $"/products/{product.Id}"
                });
        }

        return txId;
    }

    private static InventoryTransactionDto MapTransaction(InventoryTransaction t) => new()
    {
        Id = t.Id,
        TenantId = t.TenantId,
        ProductId = t.ProductId,
        ProductName = t.Product?.Name ?? string.Empty,
        ProductVariantId = t.ProductVariantId,
        VariantName = t.VariantName ?? t.ProductVariant?.Name,
        SKU = !string.IsNullOrWhiteSpace(t.VariantSKU)
            ? t.VariantSKU!
            : (t.ProductVariant?.SKU ?? t.Product?.SKU ?? string.Empty),
        Type = t.Type.ToString(),
        Quantity = t.Quantity,
        PreviousQuantity = t.PreviousQuantity,
        NewQuantity = t.NewQuantity,
        UnitCost = t.UnitCost,
        TotalCost = t.TotalCost,
        StockBatchId = t.StockBatchId,
        BatchNumber = t.StockBatch?.BatchNumber,
        ReferenceId = t.ReferenceId,
        ReferenceType = t.ReferenceType,
        Notes = t.Notes,
        CreatedAt = t.CreatedAt,
        CreatedBy = t.CreatedBy
    };

    private static StockBatchDto MapBatch(StockBatch sb) => new()
    {
        Id = sb.Id,
        TenantId = sb.TenantId,
        ProductId = sb.ProductId,
        ProductName = sb.Product?.Name ?? string.Empty,
        ProductVariantId = sb.ProductVariantId,
        VariantName = sb.ProductVariant?.Name,
        SKU = sb.ProductVariant?.SKU ?? sb.Product?.SKU ?? string.Empty,
        PurchaseItemId = sb.PurchaseItemId,
        PurchaseId = sb.PurchaseItem?.PurchaseId,
        PurchaseNumber = sb.PurchaseItem?.Purchase?.PurchaseNumber,
        SourceType = sb.SourceType.ToString(),
        SourceReferenceId = sb.SourceReferenceId,
        BatchNumber = sb.BatchNumber,
        InitialQuantity = sb.InitialQuantity,
        RemainingQuantity = sb.RemainingQuantity,
        UnitCost = sb.UnitCost,
        TotalCost = sb.TotalCost,
        RemainingValue = Math.Round(sb.RemainingQuantity * sb.UnitCost, 2),
        ReceivedAt = sb.ReceivedAt,
        Notes = sb.Notes,
        CreatedBy = sb.CreatedBy,
        CreatedAt = sb.CreatedAt
    };
}
