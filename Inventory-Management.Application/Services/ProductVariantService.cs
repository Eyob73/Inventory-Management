using System.Text.Json;
using System.Text.RegularExpressions;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Inventory_Management.Application.Services;

public class ProductVariantService : IProductVariantService
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<ProductVariant> _variantRepository;
    private readonly IGenericRepository<VariantAttribute> _attributeRepository;
    private readonly IGenericRepository<VariantAttributeValue> _attributeValueRepository;
    private readonly IGenericRepository<ProductVariantAttributeValue> _variantAttributeValueRepository;
    private readonly IGenericRepository<SaleItem> _saleItemRepository;
    private readonly IGenericRepository<PurchaseItem> _purchaseItemRepository;
    private readonly IGenericRepository<InventoryTransaction> _transactionRepository;
    private readonly IGenericRepository<StockBatch>? _stockBatchRepository;
    private readonly IBottleInventorySyncService? _bottleSyncService;
    private readonly IGenericRepository<Tenant> _tenantRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IFileStorageService _fileStorageService;
    private readonly ICurrentTenant? _currentTenant;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ILogger<ProductVariantService> _logger;

    public ProductVariantService(
        IGenericRepository<Product> productRepository,
        IGenericRepository<ProductVariant> variantRepository,
        IGenericRepository<VariantAttribute> attributeRepository,
        IGenericRepository<VariantAttributeValue> attributeValueRepository,
        IGenericRepository<ProductVariantAttributeValue> variantAttributeValueRepository,
        IGenericRepository<SaleItem> saleItemRepository,
        IGenericRepository<PurchaseItem> purchaseItemRepository,
        IGenericRepository<InventoryTransaction> transactionRepository,
        IGenericRepository<Tenant> tenantRepository,
        IUnitOfWork unitOfWork,
        IFileStorageService fileStorageService,
        ILogger<ProductVariantService> logger,
        ICurrentTenant? currentTenant = null,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        IGenericRepository<StockBatch>? stockBatchRepository = null,
        IBottleInventorySyncService? bottleSyncService = null)
    {
        _productRepository = productRepository;
        _variantRepository = variantRepository;
        _attributeRepository = attributeRepository;
        _attributeValueRepository = attributeValueRepository;
        _variantAttributeValueRepository = variantAttributeValueRepository;
        _saleItemRepository = saleItemRepository;
        _purchaseItemRepository = purchaseItemRepository;
        _transactionRepository = transactionRepository;
        _stockBatchRepository = stockBatchRepository;
        _bottleSyncService = bottleSyncService;
        _tenantRepository = tenantRepository;
        _unitOfWork = unitOfWork;
        _fileStorageService = fileStorageService;
        _logger = logger;
        _currentTenant = currentTenant;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
    }

    public async Task<IReadOnlyList<VariantAttributeDto>> GetTenantAttributesAsync(CancellationToken cancellationToken = default)
    {
        var attributes = await _attributeRepository.Query()
            .Include(a => a.Values.Where(v => !v.IsDeleted))
            .OrderBy(a => a.DisplayOrder)
            .ThenBy(a => a.Name)
            .ToListAsync(cancellationToken);

        return attributes.Select(a => new VariantAttributeDto
        {
            Id = a.Id,
            Name = a.Name,
            DisplayOrder = a.DisplayOrder,
            Values = a.Values
                .Where(v => !v.IsDeleted)
                .OrderBy(v => v.DisplayOrder)
                .ThenBy(v => v.Value)
                .Select(v => new VariantAttributeOptionDto
                {
                    ValueId = v.Id,
                    Value = v.Value,
                    DisplayOrder = v.DisplayOrder
                })
                .ToList()
        }).ToList();
    }

    public async Task<IReadOnlyList<ProductVariantDto>> GetByProductIdAsync(
        Guid productId,
        bool includeCost = true,
        CancellationToken cancellationToken = default)
    {
        var productExists = await _productRepository.Query()
            .AnyAsync(p => p.Id == productId, cancellationToken);
        if (!productExists)
        {
            throw new KeyNotFoundException($"Product {productId} not found.");
        }

        var tenantThreshold = await GetTenantLowStockThresholdAsync(cancellationToken);
        var variants = await QueryVariantsWithDetails()
            .Where(v => v.ProductId == productId)
            .OrderByDescending(v => v.IsActive)
            .ThenBy(v => v.Name)
            .ToListAsync(cancellationToken);

        var variantIds = variants.Select(v => v.Id).ToList();
        var historyIds = await GetVariantsWithHistoryAsync(variantIds, cancellationToken);

        return variants
            .Select(v => ProductDtoMapper.MapVariant(v, includeCost, tenantThreshold, historyIds.Contains(v.Id)))
            .ToList();
    }

    public async Task<ProductVariantDto> GetByIdAsync(
        Guid variantId,
        bool includeCost = true,
        CancellationToken cancellationToken = default)
    {
        var variant = await QueryVariantsWithDetails()
            .FirstOrDefaultAsync(v => v.Id == variantId, cancellationToken)
            ?? throw new KeyNotFoundException($"Product variant {variantId} not found.");

        var tenantThreshold = await GetTenantLowStockThresholdAsync(cancellationToken);
        var historyIds = await GetVariantsWithHistoryAsync([variant.Id], cancellationToken);
        return ProductDtoMapper.MapVariant(variant, includeCost, tenantThreshold, historyIds.Contains(variant.Id));
    }

    public async Task<PagedResponse<ProductVariantDto>> SearchAsync(
        ProductVariantSearchFilterDto filter,
        bool includeCost = true,
        CancellationToken cancellationToken = default)
    {
        var pageNumber = filter.PageNumber < 1 ? 1 : filter.PageNumber;
        var pageSize = filter.PageSize < 1 ? 20 : Math.Min(filter.PageSize, 200);
        var tenantThreshold = await GetTenantLowStockThresholdAsync(cancellationToken);

        var query = QueryVariantsWithDetails();

        if (filter.ProductId.HasValue)
        {
            query = query.Where(v => v.ProductId == filter.ProductId.Value);
        }

        if (filter.IsActive.HasValue)
        {
            query = query.Where(v => v.IsActive == filter.IsActive.Value);
        }

        if (filter.OutOfStockOnly == true)
        {
            query = query.Where(v => v.StockQuantity <= 0);
        }
        else if (filter.LowStockOnly == true)
        {
            query = query.Where(v =>
                (v.ReorderLevel > 0 || v.MinimumStockLevel > 0
                    ? v.StockQuantity <= Math.Max(v.MinimumStockLevel, v.ReorderLevel)
                    : v.StockQuantity <= tenantThreshold));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(v =>
                v.Name.ToLower().Contains(term)
                || v.SKU.ToLower().Contains(term)
                || (v.Barcode != null && v.Barcode.ToLower().Contains(term))
                || (v.Product != null && v.Product.Name.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(v => v.Product != null ? v.Product.Name : string.Empty)
            .ThenBy(v => v.Name)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var historyIds = await GetVariantsWithHistoryAsync(items.Select(v => v.Id).ToList(), cancellationToken);

        return new PagedResponse<ProductVariantDto>
        {
            Items = items
                .Select(v => ProductDtoMapper.MapVariant(v, includeCost, tenantThreshold, historyIds.Contains(v.Id)))
                .ToList(),
            TotalCount = totalCount,
            Page = pageNumber,
            PageSize = pageSize
        };
    }

    public async Task<ProductVariantDto> CreateVariantAsync(
        CreateProductVariantDto dto,
        CancellationToken cancellationToken = default)
    {
        var attributes = ResolveAttributeInputs(dto.Attributes, dto.AttributesJson);
        Guid createdVariantId = Guid.Empty;

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var product = await _productRepository.Query()
                .Include(p => p.Variants.Where(v => !v.IsDeleted))
                .FirstOrDefaultAsync(p => p.Id == dto.ProductId, cancellationToken)
                ?? throw new KeyNotFoundException($"Product {dto.ProductId} not found.");

            var item = new UpsertProductVariantItemDto
            {
                Name = dto.Name,
                SKU = dto.SKU,
                Barcode = dto.Barcode,
                Price = dto.Price,
                Cost = dto.Cost,
                PurchasePrice = dto.PurchasePrice,
                StockQuantity = dto.StockQuantity,
                MinimumStockLevel = dto.MinimumStockLevel,
                MaximumStockLevel = dto.MaximumStockLevel,
                ReorderLevel = dto.ReorderLevel,
                ImageUrl = dto.ImageUrl,
                IsActive = dto.IsActive,
                Attributes = attributes
            };

            string? uploadedUrl = dto.ImageUrl;
            if (dto.Image != null)
            {
                uploadedUrl = await _fileStorageService.SaveProductImageAsync(dto.Image);
            }
            item.ImageUrl = uploadedUrl;

            var createdVariant = await AddSingleVariantInternalAsync(product, item, cancellationToken);
            createdVariantId = createdVariant.Id;

            product.HasVariants = true;
            await SyncProductParentAggregatesAsync(product, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        _logger.LogInformation("Created product variant {VariantId} for product {ProductId}", createdVariantId, dto.ProductId);
        return await GetByIdAsync(createdVariantId, includeCost: true, cancellationToken);
    }

    public async Task<ProductVariantDto> UpdateVariantAsync(
        UpdateProductVariantDto dto,
        CancellationToken cancellationToken = default)
    {
        var attributes = ResolveAttributeInputs(dto.Attributes, dto.AttributesJson);

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var variant = await QueryVariantsWithDetails()
                .FirstOrDefaultAsync(v => v.Id == dto.Id, cancellationToken)
                ?? throw new KeyNotFoundException($"Product variant {dto.Id} not found.");

            var product = await _productRepository.GetByIdAsync(variant.ProductId)
                ?? throw new KeyNotFoundException($"Product {variant.ProductId} not found.");

            var item = new UpsertProductVariantItemDto
            {
                Id = dto.Id,
                Name = dto.Name,
                SKU = dto.SKU,
                Barcode = dto.Barcode,
                Price = dto.Price,
                Cost = dto.Cost,
                PurchasePrice = dto.PurchasePrice,
                StockQuantity = variant.StockQuantity,
                MinimumStockLevel = dto.MinimumStockLevel,
                MaximumStockLevel = dto.MaximumStockLevel,
                ReorderLevel = dto.ReorderLevel,
                ImageUrl = dto.ImageUrl,
                RemoveImage = dto.RemoveImage,
                IsActive = dto.IsActive,
                Attributes = attributes
            };

            if (dto.Image != null)
            {
                item.ImageUrl = await _fileStorageService.SaveProductImageAsync(dto.Image, variant.ImageUrl);
            }
            else if (dto.RemoveImage)
            {
                if (!string.IsNullOrWhiteSpace(variant.ImageUrl))
                {
                    _fileStorageService.DeleteProductImage(variant.ImageUrl);
                }
                item.ImageUrl = null;
            }
            else if (string.IsNullOrWhiteSpace(item.ImageUrl))
            {
                item.ImageUrl = variant.ImageUrl;
            }

            await UpdateSingleVariantInternalAsync(product, variant, item, cancellationToken);
            await SyncProductParentAggregatesAsync(product, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        _logger.LogInformation("Updated product variant {VariantId}", dto.Id);
        return await GetByIdAsync(dto.Id, includeCost: true, cancellationToken);
    }

    public async Task<ProductVariantDto> SetActiveStatusAsync(
        Guid variantId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var variant = await _variantRepository.GetByIdAsync(variantId)
                ?? throw new KeyNotFoundException($"Product variant {variantId} not found.");

            variant.IsActive = isActive;
            variant.UpdatedAt = DateTime.UtcNow;
            await _variantRepository.UpdateAsync(variant);

            var product = await _productRepository.GetByIdAsync(variant.ProductId);
            if (product != null)
            {
                await SyncProductParentAggregatesAsync(product, cancellationToken);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        _logger.LogInformation("Set product variant {VariantId} IsActive={IsActive}", variantId, isActive);
        return await GetByIdAsync(variantId, includeCost: true, cancellationToken);
    }

    public async Task<DeleteVariantResultDto> DeleteVariantAsync(
        Guid variantId,
        string? performedBy = null,
        CancellationToken cancellationToken = default)
    {
        ProductVariant? targetVariant = null;
        Product? parentProduct = null;
        bool hasHistory = false;

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var variant = await QueryVariantsWithDetails()
                .FirstOrDefaultAsync(v => v.Id == variantId, cancellationToken)
                ?? throw new KeyNotFoundException($"Product variant {variantId} not found.");

            targetVariant = variant;
            var historyIds = await GetVariantsWithHistoryAsync([variantId], cancellationToken);
            hasHistory = historyIds.Contains(variantId);

            parentProduct = await _productRepository.GetByIdAsync(variant.ProductId);

            if (hasHistory)
            {
                await SoftDeleteVariantInternalAsync(variant);
            }
            else
            {
                await HardDeleteVariantInternalAsync(variant, cancellationToken);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (parentProduct != null)
            {
                await SyncProductParentAggregatesAsync(parentProduct, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
        }, cancellationToken);

        var actor = string.IsNullOrWhiteSpace(performedBy) ? "System" : performedBy.Trim();
        var actionLabel = hasHistory ? "Archived (SoftDeleted)" : "PermanentlyDeleted";
        var variantName = targetVariant!.Name;
        var sku = targetVariant.SKU;
        var productName = parentProduct?.Name ?? targetVariant.Product?.Name ?? "Product";

        _logger.LogInformation(
            "Product variant {Action}: VariantId={VariantId}, ProductId={ProductId}, SKU={SKU}, Name={VariantName}, PerformedBy={PerformedBy}, TenantId={TenantId}",
            actionLabel,
            targetVariant.Id,
            targetVariant.ProductId,
            sku,
            variantName,
            actor,
            targetVariant.TenantId ?? _currentTenant?.TenantId);

        var message = hasHistory
            ? $"Variant '{variantName}' ({sku}) was archived from active inventory because it has historical transactions. Historical sales, purchases, and stock records remain preserved."
            : $"Variant '{variantName}' ({sku}) had no transaction history and was permanently deleted.";

        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            targetVariant.TenantId ?? _currentTenant?.TenantId,
            ["Admin", "Manager"],
            new NotificationDto
            {
                Title = hasHistory ? "Variant Archived" : "Variant Deleted",
                Message = hasHistory
                    ? $"Variant '{variantName}' ({sku}) of '{productName}' was archived by {actor}; historical transactions remain preserved."
                    : $"Variant '{variantName}' ({sku}) of '{productName}' was permanently deleted by {actor}.",
                Type = "warning",
                Icon = "inventory_2",
                RelatedEntityId = targetVariant.ProductId,
                RelatedEntityType = "Product",
                Link = $"/products/{targetVariant.ProductId}"
            },
            cancellationToken: cancellationToken);

        return new DeleteVariantResultDto
        {
            VariantId = targetVariant.Id,
            ProductId = targetVariant.ProductId,
            VariantName = variantName,
            SKU = sku,
            SoftDeleted = hasHistory,
            PermanentlyDeleted = !hasHistory,
            Message = message
        };
    }

    public async Task SyncProductVariantsAsync(
        Product product,
        IReadOnlyList<UpsertProductVariantItemDto> requestedVariants,
        IReadOnlyDictionary<string, IFormFile>? variantImages = null,
        bool isNewProduct = false,
        string? createdBy = null,
        CancellationToken cancellationToken = default)
    {
        var requested = requestedVariants ?? [];
        if (product.HasVariants && requested.Count == 0 && !isNewProduct)
        {
            throw new ArgumentException("A product with variants enabled must have at least one variant combination. Disable variants if you want to convert it to a simple product.");
        }

        if (product.HasVariants && requested.Count == 0 && isNewProduct)
        {
            throw new ArgumentException("Please add at least one product variant before saving.");
        }

        // Load existing non-deleted variants for this product
        var existingVariants = isNewProduct
            ? new List<ProductVariant>()
            : await QueryVariantsWithDetails()
                .Where(v => v.ProductId == product.Id)
                .ToListAsync(cancellationToken);

        var removedAuditEntries = new List<(string Name, string SKU, bool SoftDeleted)>();
        var actor = string.IsNullOrWhiteSpace(createdBy) ? "System" : createdBy.Trim();

        if (!product.HasVariants)
        {
            // Disabling variants: safely archive variants that have transaction history and permanently delete unreferenced ones
            if (existingVariants.Count > 0)
            {
                var historyIds = await GetVariantsWithHistoryAsync(existingVariants.Select(v => v.Id).ToList(), cancellationToken);

                foreach (var oldVariant in existingVariants)
                {
                    var isArchived = historyIds.Contains(oldVariant.Id);
                    if (isArchived)
                    {
                        await SoftDeleteVariantInternalAsync(oldVariant);
                    }
                    else
                    {
                        await HardDeleteVariantInternalAsync(oldVariant, cancellationToken);
                    }

                    removedAuditEntries.Add((oldVariant.Name, oldVariant.SKU, isArchived));
                    _logger.LogInformation(
                        "Variant {Action} on disabling variants: VariantId={VariantId}, ProductId={ProductId}, SKU={SKU}, Name={VariantName}, PerformedBy={PerformedBy}, TenantId={TenantId}",
                        isArchived ? "Archived (SoftDeleted)" : "PermanentlyDeleted",
                        oldVariant.Id,
                        product.Id,
                        oldVariant.SKU,
                        oldVariant.Name,
                        actor,
                        product.TenantId ?? _currentTenant?.TenantId);
                }

                await _unitOfWork.SaveChangesAsync(cancellationToken);
                await DispatchBulkRemovalAuditAsync(product, removedAuditEntries, actor, "when disabling variants on product", cancellationToken);
            }

            return;
        }

        // Identify variants to remove (not in requested IDs)
        var requestedIds = requested
            .Where(r => r.Id.HasValue && r.Id.Value != Guid.Empty)
            .Select(r => r.Id!.Value)
            .ToHashSet();

        var variantsToDelete = existingVariants
            .Where(ev => !requestedIds.Contains(ev.Id))
            .ToList();

        if (variantsToDelete.Count > 0)
        {
            var historyIds = await GetVariantsWithHistoryAsync(variantsToDelete.Select(v => v.Id).ToList(), cancellationToken);

            foreach (var variant in variantsToDelete)
            {
                var isArchived = historyIds.Contains(variant.Id);
                if (isArchived)
                {
                    await SoftDeleteVariantInternalAsync(variant);
                }
                else
                {
                    await HardDeleteVariantInternalAsync(variant, cancellationToken);
                }

                removedAuditEntries.Add((variant.Name, variant.SKU, isArchived));
                _logger.LogInformation(
                    "Variant {Action} during product update: VariantId={VariantId}, ProductId={ProductId}, SKU={SKU}, Name={VariantName}, PerformedBy={PerformedBy}, TenantId={TenantId}",
                    isArchived ? "Archived (SoftDeleted)" : "PermanentlyDeleted",
                    variant.Id,
                    product.Id,
                    variant.SKU,
                    variant.Name,
                    actor,
                    product.TenantId ?? _currentTenant?.TenantId);
            }

            // Persist removals first so freed SKUs, barcodes, and combination keys don't conflict on inserts/updates
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await DispatchBulkRemovalAuditAsync(product, removedAuditEntries, actor, "during product update", cancellationToken);
        }

        // Local caches for attribute resolution within this transaction
        var attributeCache = new Dictionary<string, VariantAttribute>(StringComparer.OrdinalIgnoreCase);
        var valueCache = new Dictionary<(Guid AttrId, string NormalizedVal), VariantAttributeValue>();

        // Pre-validate intra-batch uniqueness of SKUs, Barcodes, and CombinationKeys after resolving attributes
        var batchSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var batchBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var batchCombinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var resolvedItems = new List<(UpsertProductVariantItemDto Item, List<(VariantAttribute Attr, VariantAttributeValue Val, int AttrOrder)> Pairs, string CombinationKey, string DisplayName, string Sku, string? Barcode)>();

        for (var i = 0; i < requested.Count; i++)
        {
            var item = requested[i];
            ValidateVariantFinancialAndStockFields(item);

            var pairs = await ResolveAndUpsertAttributePairsAsync(item.Attributes, attributeCache, valueCache, cancellationToken);
            var combinationKey = ProductDtoMapper.BuildCombinationKey(pairs.Select(p => (p.Attr.Id, p.Val.Id)));
            var displayName = !string.IsNullOrWhiteSpace(item.Name)
                ? item.Name.Trim()
                : ProductDtoMapper.BuildVariantDisplayName(pairs.Select(p => (p.Val.Value, p.AttrOrder, p.Attr.Name)));

            if (!batchCombinations.Add(combinationKey))
            {
                throw new ArgumentException($"Duplicate variant combination '{displayName}'. Each combination must be unique.");
            }

            var sku = string.IsNullOrWhiteSpace(item.SKU)
                ? await GenerateUniqueVariantSkuAsync(product.SKU, pairs.Select(p => p.Val.Value), batchSkus, cancellationToken)
                : item.SKU.Trim();

            if (!batchSkus.Add(sku))
            {
                throw new ArgumentException($"Duplicate variant SKU '{sku}' in the submitted variants.");
            }

            var barcode = string.IsNullOrWhiteSpace(item.Barcode) ? null : item.Barcode.Trim();
            if (barcode != null && !batchBarcodes.Add(barcode))
            {
                throw new ArgumentException($"Duplicate variant barcode '{barcode}' in the submitted variants.");
            }

            resolvedItems.Add((item, pairs, combinationKey, displayName, sku, barcode));
        }

        // Handle uploaded variant images mapped via ImageFieldKey
        foreach (var entry in resolvedItems)
        {
            if (variantImages != null &&
                !string.IsNullOrWhiteSpace(entry.Item.ImageFieldKey) &&
                variantImages.TryGetValue(entry.Item.ImageFieldKey, out var file))
            {
                string? oldUrl = null;
                if (entry.Item.Id.HasValue)
                {
                    oldUrl = existingVariants.FirstOrDefault(v => v.Id == entry.Item.Id.Value)?.ImageUrl;
                }
                entry.Item.ImageUrl = await _fileStorageService.SaveProductImageAsync(file, oldUrl);
                entry.Item.RemoveImage = false;
            }
        }

        // Ensure no SKU/Barcode/Combination collides with other DB products or variants (outside kept IDs)
        var existingKeptMap = existingVariants
            .Where(ev => requestedIds.Contains(ev.Id))
            .ToDictionary(ev => ev.Id);

        foreach (var entry in resolvedItems)
        {
            var excludeVariantId = entry.Item.Id.HasValue && existingKeptMap.ContainsKey(entry.Item.Id.Value)
                ? entry.Item.Id
                : null;

            await ValidateSkuAndBarcodeUniquenessAsync(entry.Sku, entry.Barcode, excludeProductId: null, excludeVariantId: excludeVariantId, cancellationToken);
        }

        var now = DateTime.UtcNow;

        foreach (var (item, pairs, combinationKey, displayName, sku, barcode) in resolvedItems)
        {
            if (item.Id.HasValue && existingKeptMap.TryGetValue(item.Id.Value, out var existing))
            {
                existing.Name = displayName;
                existing.SKU = sku;
                existing.Barcode = barcode;
                existing.CombinationKey = combinationKey;
                existing.Price = item.Price;
                existing.Cost = item.Cost;
                if (item.PurchasePrice.HasValue)
                {
                    existing.PurchasePrice = item.PurchasePrice.Value;
                }
                else if (existing.PurchasePrice <= 0)
                {
                    existing.PurchasePrice = item.Cost;
                }
                existing.MinimumStockLevel = item.MinimumStockLevel;
                existing.MaximumStockLevel = item.MaximumStockLevel;
                existing.ReorderLevel = item.ReorderLevel;
                existing.IsActive = item.IsActive;
                existing.UpdatedAt = now;

                if (item.RemoveImage)
                {
                    if (!string.IsNullOrWhiteSpace(existing.ImageUrl))
                    {
                        _fileStorageService.DeleteProductImage(existing.ImageUrl);
                    }
                    existing.ImageUrl = null;
                }
                else if (!string.IsNullOrWhiteSpace(item.ImageUrl))
                {
                    existing.ImageUrl = item.ImageUrl;
                }

                await SyncVariantAttributeLinksAsync(existing, pairs, cancellationToken);
                await _variantRepository.UpdateAsync(existing);
            }
            else
            {
                var openingStock = Math.Max(0, item.StockQuantity);
                var newVariant = new ProductVariant
                {
                    Id = Guid.NewGuid(),
                    TenantId = product.TenantId ?? _currentTenant?.TenantId,
                    ProductId = product.Id,
                    Name = displayName,
                    SKU = sku,
                    Barcode = barcode,
                    CombinationKey = combinationKey,
                    Price = item.Price,
                    Cost = item.Cost,
                    PurchasePrice = item.PurchasePrice ?? item.Cost,
                    StockQuantity = openingStock,
                    MinimumStockLevel = item.MinimumStockLevel,
                    MaximumStockLevel = item.MaximumStockLevel,
                    ReorderLevel = item.ReorderLevel,
                    ImageUrl = item.RemoveImage ? null : item.ImageUrl,
                    IsActive = item.IsActive,
                    CreatedAt = now,
                    UpdatedAt = now
                };

                await _variantRepository.AddAsync(newVariant);

                foreach (var pair in pairs)
                {
                    await _variantAttributeValueRepository.AddAsync(new ProductVariantAttributeValue
                    {
                        Id = Guid.NewGuid(),
                        TenantId = product.TenantId ?? _currentTenant?.TenantId,
                        ProductVariantId = newVariant.Id,
                        VariantAttributeValueId = pair.Val.Id,
                        CreatedAt = now
                    });
                }

                if (openingStock > 0)
                {
                    var tenantId = product.TenantId ?? _currentTenant?.TenantId;
                    var openingUnitCost = Math.Round(StockBatchHelper.GetDefaultVariantCost(newVariant, product), 2);
                    var openingTotalCost = Math.Round(openingStock * openingUnitCost, 2);
                    Guid? openingBatchId = null;

                    if (_stockBatchRepository != null)
                    {
                        var batch = await StockBatchHelper.CreateBatchAsync(
                            _stockBatchRepository,
                            tenantId,
                            product.Id,
                            newVariant.Id,
                            openingStock,
                            openingUnitCost,
                            StockBatchSourceType.OpeningStock,
                            $"OPEN-{newVariant.SKU}",
                            now,
                            notes: $"Opening stock for variant {newVariant.Name} ({newVariant.SKU})",
                            createdBy: createdBy ?? "System");
                        openingBatchId = batch.Id;
                    }

                    await _transactionRepository.AddAsync(new InventoryTransaction
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ProductId = product.Id,
                        ProductVariantId = newVariant.Id,
                        VariantName = newVariant.Name,
                        VariantSKU = newVariant.SKU,
                        Type = InventoryTransactionType.Adjustment,
                        Quantity = openingStock,
                        PreviousQuantity = 0,
                        NewQuantity = openingStock,
                        UnitCost = openingUnitCost,
                        TotalCost = openingTotalCost,
                        StockBatchId = openingBatchId,
                        ReferenceType = "OpeningStock",
                        Notes = $"Opening stock for variant {newVariant.Name} ({newVariant.SKU})",
                        CreatedAt = now,
                        CreatedBy = createdBy ?? "System"
                    });

                    if (_bottleSyncService != null)
                    {
                        await _bottleSyncService.ApplyInventoryStockDeltaAsync(
                            product,
                            openingStock,
                            referenceType: "OpeningStock",
                            referenceId: newVariant.Id,
                            notes: $"Opening stock for variant {newVariant.Name} ({newVariant.SKU})",
                            createdBy: createdBy ?? "System",
                            idempotencyKey: $"opening:variant:{newVariant.Id}",
                            transactionTypeOverride: BottleTransactionType.Received,
                            cancellationToken: cancellationToken);
                    }
                }
            }
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await SyncProductParentAggregatesAsync(product, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<ProductVariant> AddSingleVariantInternalAsync(
        Product product,
        UpsertProductVariantItemDto item,
        CancellationToken cancellationToken)
    {
        ValidateVariantFinancialAndStockFields(item);

        var attributeCache = new Dictionary<string, VariantAttribute>(StringComparer.OrdinalIgnoreCase);
        var valueCache = new Dictionary<(Guid AttrId, string NormalizedVal), VariantAttributeValue>();
        var pairs = await ResolveAndUpsertAttributePairsAsync(item.Attributes, attributeCache, valueCache, cancellationToken);
        var combinationKey = ProductDtoMapper.BuildCombinationKey(pairs.Select(p => (p.Attr.Id, p.Val.Id)));
        var displayName = !string.IsNullOrWhiteSpace(item.Name)
            ? item.Name.Trim()
            : ProductDtoMapper.BuildVariantDisplayName(pairs.Select(p => (p.Val.Value, p.AttrOrder, p.Attr.Name)));

        var combinationExists = await _variantRepository.Query()
            .AnyAsync(v => v.ProductId == product.Id && v.CombinationKey == combinationKey, cancellationToken);
        if (combinationExists)
        {
            throw new ArgumentException($"A variant with combination '{displayName}' already exists for this product.");
        }

        var sku = string.IsNullOrWhiteSpace(item.SKU)
            ? await GenerateUniqueVariantSkuAsync(product.SKU, pairs.Select(p => p.Val.Value), new HashSet<string>(StringComparer.OrdinalIgnoreCase), cancellationToken)
            : item.SKU.Trim();
        var barcode = string.IsNullOrWhiteSpace(item.Barcode) ? null : item.Barcode.Trim();

        await ValidateSkuAndBarcodeUniquenessAsync(sku, barcode, excludeProductId: null, excludeVariantId: null, cancellationToken);

        var now = DateTime.UtcNow;
        var openingStock = Math.Max(0, item.StockQuantity);
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            TenantId = product.TenantId ?? _currentTenant?.TenantId,
            ProductId = product.Id,
            Name = displayName,
            SKU = sku,
            Barcode = barcode,
            CombinationKey = combinationKey,
            Price = item.Price,
            Cost = item.Cost,
            PurchasePrice = item.PurchasePrice ?? item.Cost,
            StockQuantity = openingStock,
            MinimumStockLevel = item.MinimumStockLevel,
            MaximumStockLevel = item.MaximumStockLevel,
            ReorderLevel = item.ReorderLevel,
            ImageUrl = item.ImageUrl,
            IsActive = item.IsActive,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _variantRepository.AddAsync(variant);

        foreach (var pair in pairs)
        {
            await _variantAttributeValueRepository.AddAsync(new ProductVariantAttributeValue
            {
                Id = Guid.NewGuid(),
                TenantId = product.TenantId ?? _currentTenant?.TenantId,
                ProductVariantId = variant.Id,
                VariantAttributeValueId = pair.Val.Id,
                CreatedAt = now
            });
        }

        if (openingStock > 0)
        {
            var tenantId = product.TenantId ?? _currentTenant?.TenantId;
            var openingUnitCost = Math.Round(StockBatchHelper.GetDefaultVariantCost(variant, product), 2);
            var openingTotalCost = Math.Round(openingStock * openingUnitCost, 2);
            Guid? openingBatchId = null;

            if (_stockBatchRepository != null)
            {
                var batch = await StockBatchHelper.CreateBatchAsync(
                    _stockBatchRepository,
                    tenantId,
                    product.Id,
                    variant.Id,
                    openingStock,
                    openingUnitCost,
                    StockBatchSourceType.OpeningStock,
                    $"OPEN-{variant.SKU}",
                    now,
                    notes: $"Opening stock for variant {variant.Name} ({variant.SKU})",
                    createdBy: "System");
                openingBatchId = batch.Id;
            }

            await _transactionRepository.AddAsync(new InventoryTransaction
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProductId = product.Id,
                ProductVariantId = variant.Id,
                VariantName = variant.Name,
                VariantSKU = variant.SKU,
                Type = InventoryTransactionType.Adjustment,
                Quantity = openingStock,
                PreviousQuantity = 0,
                NewQuantity = openingStock,
                UnitCost = openingUnitCost,
                TotalCost = openingTotalCost,
                StockBatchId = openingBatchId,
                ReferenceType = "OpeningStock",
                Notes = $"Opening stock for variant {variant.Name} ({variant.SKU})",
                CreatedAt = now,
                CreatedBy = "System"
            });

            if (_bottleSyncService != null)
            {
                await _bottleSyncService.ApplyInventoryStockDeltaAsync(
                    product,
                    openingStock,
                    referenceType: "OpeningStock",
                    referenceId: variant.Id,
                    notes: $"Opening stock for variant {variant.Name} ({variant.SKU})",
                    createdBy: "System",
                    idempotencyKey: $"opening:variant:{variant.Id}",
                    transactionTypeOverride: BottleTransactionType.Received,
                    cancellationToken: cancellationToken);
            }
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return variant;
    }

    private async Task UpdateSingleVariantInternalAsync(
        Product product,
        ProductVariant existing,
        UpsertProductVariantItemDto item,
        CancellationToken cancellationToken)
    {
        ValidateVariantFinancialAndStockFields(item);

        var attributeCache = new Dictionary<string, VariantAttribute>(StringComparer.OrdinalIgnoreCase);
        var valueCache = new Dictionary<(Guid AttrId, string NormalizedVal), VariantAttributeValue>();
        var pairs = await ResolveAndUpsertAttributePairsAsync(item.Attributes, attributeCache, valueCache, cancellationToken);
        var combinationKey = ProductDtoMapper.BuildCombinationKey(pairs.Select(p => (p.Attr.Id, p.Val.Id)));
        var displayName = !string.IsNullOrWhiteSpace(item.Name)
            ? item.Name.Trim()
            : ProductDtoMapper.BuildVariantDisplayName(pairs.Select(p => (p.Val.Value, p.AttrOrder, p.Attr.Name)));

        var combinationExists = await _variantRepository.Query()
            .AnyAsync(v => v.ProductId == product.Id && v.Id != existing.Id && v.CombinationKey == combinationKey, cancellationToken);
        if (combinationExists)
        {
            throw new ArgumentException($"Another variant with combination '{displayName}' already exists for this product.");
        }

        var sku = string.IsNullOrWhiteSpace(item.SKU) ? existing.SKU : item.SKU.Trim();
        var barcode = string.IsNullOrWhiteSpace(item.Barcode) ? null : item.Barcode.Trim();
        await ValidateSkuAndBarcodeUniquenessAsync(sku, barcode, excludeProductId: null, excludeVariantId: existing.Id, cancellationToken);

        existing.Name = displayName;
        existing.SKU = sku;
        existing.Barcode = barcode;
        existing.CombinationKey = combinationKey;
        existing.Price = item.Price;
        existing.Cost = item.Cost;
        if (item.PurchasePrice.HasValue)
        {
            existing.PurchasePrice = item.PurchasePrice.Value;
        }
        else if (existing.PurchasePrice <= 0)
        {
            existing.PurchasePrice = item.Cost;
        }
        existing.MinimumStockLevel = item.MinimumStockLevel;
        existing.MaximumStockLevel = item.MaximumStockLevel;
        existing.ReorderLevel = item.ReorderLevel;
        existing.IsActive = item.IsActive;
        existing.ImageUrl = item.RemoveImage ? null : item.ImageUrl;
        existing.UpdatedAt = DateTime.UtcNow;

        await SyncVariantAttributeLinksAsync(existing, pairs, cancellationToken);
        await _variantRepository.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task SyncVariantAttributeLinksAsync(
        ProductVariant variant,
        List<(VariantAttribute Attr, VariantAttributeValue Val, int AttrOrder)> desiredPairs,
        CancellationToken cancellationToken)
    {
        var desiredValueIds = desiredPairs.Select(p => p.Val.Id).ToHashSet();
        var existingLinks = await _variantAttributeValueRepository.Query()
            .Where(l => l.ProductVariantId == variant.Id)
            .ToListAsync(cancellationToken);

        var existingValueIds = existingLinks.Select(l => l.VariantAttributeValueId).ToHashSet();

        foreach (var link in existingLinks.Where(l => !desiredValueIds.Contains(l.VariantAttributeValueId)))
        {
            await _variantAttributeValueRepository.SoftDeleteAsync(link.Id);
        }

        var now = DateTime.UtcNow;
        foreach (var pair in desiredPairs.Where(p => !existingValueIds.Contains(p.Val.Id)))
        {
            await _variantAttributeValueRepository.AddAsync(new ProductVariantAttributeValue
            {
                Id = Guid.NewGuid(),
                TenantId = variant.TenantId ?? _currentTenant?.TenantId,
                ProductVariantId = variant.Id,
                VariantAttributeValueId = pair.Val.Id,
                CreatedAt = now
            });
        }
    }

    private async Task SoftDeleteVariantInternalAsync(ProductVariant variant)
    {
        var now = DateTime.UtcNow;
        variant.IsActive = false;
        variant.IsDeleted = true;
        variant.DeletedAt = now;
        variant.UpdatedAt = now;
        await _variantRepository.UpdateAsync(variant);

        var links = variant.VariantAttributeValues?.Where(l => !l.IsDeleted).ToList()
            ?? await _variantAttributeValueRepository.Query()
                .Where(l => l.ProductVariantId == variant.Id && !l.IsDeleted)
                .ToListAsync();

        foreach (var link in links)
        {
            await _variantAttributeValueRepository.SoftDeleteAsync(link.Id);
        }
    }

    private async Task HardDeleteVariantInternalAsync(
        ProductVariant variant,
        CancellationToken cancellationToken)
    {
        var tenantId = variant.TenantId ?? _currentTenant?.TenantId;

        if (!string.IsNullOrWhiteSpace(variant.ImageUrl))
        {
            var stillReferenced = await _variantRepository.Query()
                .IgnoreQueryFilters()
                .AnyAsync(v => v.Id != variant.Id && v.ImageUrl == variant.ImageUrl, cancellationToken);
            if (!stillReferenced)
            {
                _fileStorageService.DeleteProductImage(variant.ImageUrl);
            }
        }

        var linkIds = await _variantAttributeValueRepository.Query()
            .IgnoreQueryFilters()
            .Where(l => l.ProductVariantId == variant.Id && (!tenantId.HasValue || l.TenantId == tenantId))
            .Select(l => l.Id)
            .ToListAsync(cancellationToken);

        foreach (var linkId in linkIds)
        {
            await _variantAttributeValueRepository.HardDeleteAsync(linkId);
        }

        await _variantRepository.HardDeleteAsync(variant.Id);
    }

    private async Task DispatchBulkRemovalAuditAsync(
        Product product,
        List<(string Name, string SKU, bool SoftDeleted)> removed,
        string actor,
        string contextNote,
        CancellationToken cancellationToken)
    {
        if (removed.Count == 0 || _notificationService == null)
        {
            return;
        }

        var archived = removed.Where(r => r.SoftDeleted).Select(r => $"{r.Name} ({r.SKU})").ToList();
        var deleted = removed.Where(r => !r.SoftDeleted).Select(r => $"{r.Name} ({r.SKU})").ToList();
        var parts = new List<string>();
        if (archived.Count > 0)
            parts.Add($"archived with history preserved: {string.Join(", ", archived)}");
        if (deleted.Count > 0)
            parts.Add($"permanently deleted: {string.Join(", ", deleted)}");

        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            product.TenantId ?? _currentTenant?.TenantId,
            ["Admin", "Manager"],
            new NotificationDto
            {
                Title = "Product Variants Removed",
                Message = $"Updated '{product.Name}' ({contextNote}) by {actor} — {string.Join("; ", parts)}.",
                Type = "warning",
                Icon = "inventory_2",
                RelatedEntityId = product.Id,
                RelatedEntityType = "Product",
                Link = $"/products/{product.Id}"
            },
            cancellationToken: cancellationToken);
    }

    private async Task SyncProductParentAggregatesAsync(Product product, CancellationToken cancellationToken)
    {
        if (!product.HasVariants)
        {
            return;
        }

        var variants = await _variantRepository.Query()
            .Where(v => v.ProductId == product.Id && !v.IsDeleted)
            .ToListAsync(cancellationToken);

        product.QuantityInStock = variants.Sum(v => v.StockQuantity);
        if (variants.Count > 0)
        {
            var pricePool = variants.Where(v => v.IsActive).ToList();
            if (pricePool.Count == 0)
            {
                pricePool = variants;
            }

            if (product.Price <= 0)
            {
                product.Price = pricePool.Min(v => v.Price);
            }

            if (product.Cost <= 0)
            {
                product.Cost = pricePool.Min(v => v.Cost);
            }
        }

        product.UpdatedAt = DateTime.UtcNow;
        await _productRepository.UpdateAsync(product);
    }

    private async Task<List<(VariantAttribute Attr, VariantAttributeValue Val, int AttrOrder)>> ResolveAndUpsertAttributePairsAsync(
        IReadOnlyList<VariantAttributeInputDto> inputs,
        Dictionary<string, VariantAttribute> attributeCache,
        Dictionary<(Guid AttrId, string NormalizedVal), VariantAttributeValue> valueCache,
        CancellationToken cancellationToken)
    {
        if (inputs == null || inputs.Count == 0)
        {
            throw new ArgumentException("Each variant must specify at least one attribute and value.");
        }

        var seenAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<(VariantAttribute, VariantAttributeValue, int)>();
        var now = DateTime.UtcNow;

        for (var idx = 0; idx < inputs.Count; idx++)
        {
            var rawAttr = inputs[idx].AttributeName?.Trim() ?? string.Empty;
            var rawVal = inputs[idx].Value?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(rawAttr) || string.IsNullOrWhiteSpace(rawVal))
            {
                throw new ArgumentException("Attribute name and value cannot be empty.");
            }

            if (rawAttr.Length > 100 || rawVal.Length > 100)
            {
                throw new ArgumentException("Attribute name and value cannot exceed 100 characters.");
            }

            var normalizedAttr = rawAttr.ToUpperInvariant();
            if (!seenAttributes.Add(normalizedAttr))
            {
                throw new ArgumentException($"Attribute '{rawAttr}' cannot appear more than once on the same variant.");
            }

            if (!attributeCache.TryGetValue(normalizedAttr, out var attribute))
            {
                attribute = await _attributeRepository.Query()
                    .FirstOrDefaultAsync(a => a.NormalizedName == normalizedAttr, cancellationToken);

                if (attribute == null)
                {
                    attribute = new VariantAttribute
                    {
                        Id = Guid.NewGuid(),
                        TenantId = _currentTenant?.TenantId,
                        Name = rawAttr,
                        NormalizedName = normalizedAttr,
                        DisplayOrder = inputs[idx].AttributeDisplayOrder ?? idx,
                        CreatedAt = now
                    };
                    await _attributeRepository.AddAsync(attribute);
                }

                attributeCache[normalizedAttr] = attribute;
            }

            var normalizedVal = rawVal.ToUpperInvariant();
            var valueKey = (attribute.Id, normalizedVal);
            if (!valueCache.TryGetValue(valueKey, out var attributeValue))
            {
                attributeValue = await _attributeValueRepository.Query()
                    .FirstOrDefaultAsync(v => v.VariantAttributeId == attribute.Id && v.NormalizedValue == normalizedVal, cancellationToken);

                if (attributeValue == null)
                {
                    attributeValue = new VariantAttributeValue
                    {
                        Id = Guid.NewGuid(),
                        TenantId = _currentTenant?.TenantId,
                        VariantAttributeId = attribute.Id,
                        VariantAttribute = attribute,
                        Value = rawVal,
                        NormalizedValue = normalizedVal,
                        DisplayOrder = inputs[idx].ValueDisplayOrder ?? idx,
                        CreatedAt = now
                    };
                    await _attributeValueRepository.AddAsync(attributeValue);
                }
                else if (attributeValue.VariantAttribute == null)
                {
                    attributeValue.VariantAttribute = attribute;
                }

                valueCache[valueKey] = attributeValue;
            }

            result.Add((attribute, attributeValue, inputs[idx].AttributeDisplayOrder ?? idx));
        }

        return result;
    }

    private async Task ValidateSkuAndBarcodeUniquenessAsync(
        string sku,
        string? barcode,
        Guid? excludeProductId,
        Guid? excludeVariantId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            throw new ArgumentException("Variant SKU is required.");
        }

        if (sku.Length > 50)
        {
            throw new ArgumentException($"SKU '{sku}' exceeds 50 characters.");
        }

        var normalizedSku = sku.Trim().ToLowerInvariant();

        var skuOnProduct = await _productRepository.Query()
            .AnyAsync(p => (!excludeProductId.HasValue || p.Id != excludeProductId.Value)
                && p.SKU.ToLower() == normalizedSku, cancellationToken);

        var skuOnVariant = await _variantRepository.Query()
            .AnyAsync(v => (!excludeVariantId.HasValue || v.Id != excludeVariantId.Value)
                && v.SKU.ToLower() == normalizedSku, cancellationToken);

        if (skuOnProduct || skuOnVariant)
        {
            throw new ArgumentException($"SKU '{sku}' is already in use by another product or variant.");
        }

        if (!string.IsNullOrWhiteSpace(barcode))
        {
            if (barcode.Length > 50)
            {
                throw new ArgumentException($"Barcode '{barcode}' exceeds 50 characters.");
            }

            var normalizedBarcode = barcode.Trim().ToLowerInvariant();
            var barcodeOnProduct = await _productRepository.Query()
                .AnyAsync(p => (!excludeProductId.HasValue || p.Id != excludeProductId.Value)
                    && p.Barcode != null
                    && p.Barcode.ToLower() == normalizedBarcode, cancellationToken);

            var barcodeOnVariant = await _variantRepository.Query()
                .AnyAsync(v => (!excludeVariantId.HasValue || v.Id != excludeVariantId.Value)
                    && v.Barcode != null
                    && v.Barcode.ToLower() == normalizedBarcode, cancellationToken);

            if (barcodeOnProduct || barcodeOnVariant)
            {
                throw new ArgumentException($"Barcode '{barcode}' is already in use by another product or variant.");
            }
        }
    }

    private async Task<string> GenerateUniqueVariantSkuAsync(
        string parentSku,
        IEnumerable<string> attributeValues,
        HashSet<string> batchSkus,
        CancellationToken cancellationToken)
    {
        var basePart = SlugifySkuPart(parentSku, 14);
        if (string.IsNullOrEmpty(basePart))
        {
            basePart = "VAR";
        }

        var suffixParts = attributeValues
            .Select(v => SlugifySkuPart(v, 8))
            .Where(s => !string.IsNullOrEmpty(s));

        var candidateBase = $"{basePart}-{string.Join("-", suffixParts)}";
        if (candidateBase.Length > 42)
        {
            candidateBase = candidateBase[..42].TrimEnd('-');
        }

        var candidate = candidateBase;
        var counter = 1;
        while (batchSkus.Contains(candidate) || await SkuExistsInDbAsync(candidate, cancellationToken))
        {
            var suffix = $"-{counter++}";
            var prefixMax = Math.Max(1, 50 - suffix.Length);
            var trimmed = candidateBase.Length > prefixMax ? candidateBase[..prefixMax] : candidateBase;
            candidate = $"{trimmed}{suffix}";
        }

        return candidate;
    }

    private async Task<bool> SkuExistsInDbAsync(string sku, CancellationToken cancellationToken)
    {
        var lower = sku.ToLowerInvariant();
        return await _productRepository.Query().AnyAsync(p => p.SKU.ToLower() == lower, cancellationToken)
            || await _variantRepository.Query().AnyAsync(v => v.SKU.ToLower() == lower, cancellationToken);
    }

    private static string SlugifySkuPart(string input, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var cleaned = Regex.Replace(input.Trim().ToUpperInvariant(), @"[^A-Z0-9]+", string.Empty);
        return cleaned.Length > maxLength ? cleaned[..maxLength] : cleaned;
    }

    private static void ValidateVariantFinancialAndStockFields(UpsertProductVariantItemDto item)
    {
        if (item.Price < 0)
        {
            throw new ArgumentException("Variant selling price cannot be negative.");
        }

        if (item.Cost < 0)
        {
            throw new ArgumentException("Variant cost price cannot be negative.");
        }

        if (item.PurchasePrice.HasValue && item.PurchasePrice.Value < 0)
        {
            throw new ArgumentException("Variant purchase price cannot be negative.");
        }

        if (item.StockQuantity < 0)
        {
            throw new ArgumentException("Variant stock quantity cannot be negative.");
        }

        if (item.MinimumStockLevel < 0 || item.ReorderLevel < 0)
        {
            throw new ArgumentException("Variant minimum stock level and reorder level cannot be negative.");
        }

        if (item.MaximumStockLevel.HasValue && item.MaximumStockLevel.Value < item.MinimumStockLevel)
        {
            throw new ArgumentException("Variant maximum stock level cannot be less than minimum stock level.");
        }
    }

    private static List<VariantAttributeInputDto> ResolveAttributeInputs(
        List<VariantAttributeInputDto> directAttributes,
        string? attributesJson)
    {
        if (directAttributes != null && directAttributes.Count > 0)
        {
            return directAttributes;
        }

        if (string.IsNullOrWhiteSpace(attributesJson))
        {
            return [];
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<List<VariantAttributeInputDto>>(
                attributesJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return parsed ?? [];
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Invalid variant attributes JSON: {ex.Message}");
        }
    }

    private IQueryable<ProductVariant> QueryVariantsWithDetails()
    {
        return _variantRepository.Query()
            .Include(v => v.Product)
            .Include(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                .ThenInclude(l => l.VariantAttributeValue!)
                    .ThenInclude(val => val.VariantAttribute)
            .Where(v => !v.IsDeleted && v.Product != null && !v.Product.IsDeleted);
    }

    private async Task<HashSet<Guid>> GetVariantsWithHistoryAsync(
        IReadOnlyCollection<Guid> variantIds,
        CancellationToken cancellationToken)
    {
        if (variantIds.Count == 0)
        {
            return [];
        }

        var inSales = await _saleItemRepository.Query()
            .Where(s => s.ProductVariantId.HasValue && variantIds.Contains(s.ProductVariantId.Value))
            .Select(s => s.ProductVariantId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

        var inPurchases = await _purchaseItemRepository.Query()
            .Where(p => p.ProductVariantId.HasValue && variantIds.Contains(p.ProductVariantId.Value))
            .Select(p => p.ProductVariantId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

        var inTransactions = await _transactionRepository.Query()
            .Where(t => t.ProductVariantId.HasValue && variantIds.Contains(t.ProductVariantId.Value))
            .Select(t => t.ProductVariantId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

        var combined = new HashSet<Guid>(inSales);
        combined.UnionWith(inPurchases);
        combined.UnionWith(inTransactions);
        return combined;
    }

    private async Task<int> GetTenantLowStockThresholdAsync(CancellationToken cancellationToken)
    {
        if (_currentTenant?.TenantId == null)
        {
            return 10;
        }

        var threshold = await _tenantRepository.Query()
            .Where(t => t.Id == _currentTenant.TenantId.Value)
            .Select(t => (int?)t.LowStockThreshold)
            .FirstOrDefaultAsync(cancellationToken);

        return threshold ?? 10;
    }
}
