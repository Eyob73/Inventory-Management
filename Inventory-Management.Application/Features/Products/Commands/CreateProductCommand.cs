using System.Text.Json;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.Products.Commands;

public record CreateProductCommand(CreateProductDto Dto) : IRequest<ProductDto>;

public class CreateProductCommandHandler : IRequestHandler<CreateProductCommand, ProductDto>
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<BottleType> _bottleTypeRepository;
    private readonly IGenericRepository<Category>? _categoryRepository;
    private readonly IGenericRepository<Supplier>? _supplierRepository;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;
    private readonly IGenericRepository<InventoryTransaction>? _transactionRepository;
    private readonly IGenericRepository<StockBatch>? _stockBatchRepository;
    private readonly IBottleInventorySyncService? _bottleSyncService;
    private readonly IProductVariantService? _productVariantService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IFileStorageService _fileStorageService;
    private readonly INotificationService _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ICurrentTenant? _currentTenant;

    public CreateProductCommandHandler(
        IGenericRepository<Product> productRepository,
        IGenericRepository<BottleType> bottleTypeRepository,
        IUnitOfWork unitOfWork,
        IFileStorageService fileStorageService,
        INotificationService notificationService,
        IGenericRepository<Category>? categoryRepository = null,
        IGenericRepository<Supplier>? supplierRepository = null,
        IBackgroundTaskQueue? taskQueue = null,
        ICurrentTenant? currentTenant = null,
        IProductVariantService? productVariantService = null,
        IGenericRepository<ProductVariant>? variantRepository = null,
        IGenericRepository<InventoryTransaction>? transactionRepository = null,
        IGenericRepository<StockBatch>? stockBatchRepository = null,
        IBottleInventorySyncService? bottleSyncService = null)
    {
        _productRepository = productRepository;
        _bottleTypeRepository = bottleTypeRepository;
        _unitOfWork = unitOfWork;
        _fileStorageService = fileStorageService;
        _notificationService = notificationService;
        _categoryRepository = categoryRepository;
        _supplierRepository = supplierRepository;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
        _productVariantService = productVariantService;
        _variantRepository = variantRepository;
        _transactionRepository = transactionRepository;
        _stockBatchRepository = stockBatchRepository;
        _bottleSyncService = bottleSyncService;
    }

    public async Task<ProductDto> Handle(CreateProductCommand command, CancellationToken cancellationToken)
    {
        var dto = command.Dto;
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new ArgumentException("Name is required.");

        var variants = ParseVariants(dto.VariantsJson);
        var hasVariants = dto.HasVariants || variants.Count > 0;

        string sku;
        if (!string.IsNullOrWhiteSpace(dto.SKU))
        {
            sku = dto.SKU.Trim();
        }
        else if (hasVariants)
        {
            sku = $"PRD-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
        }
        else
        {
            throw new ArgumentException("SKU is required.");
        }

        var lowerSku = sku.ToLowerInvariant();
        var skuTakenOnProduct = await _productRepository.Query()
            .AnyAsync(p => p.SKU.ToLower() == lowerSku, cancellationToken);
        var skuTakenOnVariant = _variantRepository != null && await _variantRepository.Query()
            .AnyAsync(v => v.SKU.ToLower() == lowerSku, cancellationToken);
        if (skuTakenOnProduct || skuTakenOnVariant)
            throw new ArgumentException($"SKU '{sku}' already exists.");

        string? barcode = string.IsNullOrWhiteSpace(dto.Barcode) ? null : dto.Barcode.Trim();
        if (barcode != null)
        {
            var lowerBarcode = barcode.ToLowerInvariant();
            var barcodeTakenOnProduct = await _productRepository.Query()
                .AnyAsync(p => p.Barcode != null && p.Barcode.ToLower() == lowerBarcode, cancellationToken);
            var barcodeTakenOnVariant = _variantRepository != null && await _variantRepository.Query()
                .AnyAsync(v => v.Barcode != null && v.Barcode.ToLower() == lowerBarcode, cancellationToken);
            if (barcodeTakenOnProduct || barcodeTakenOnVariant)
                throw new ArgumentException($"Barcode '{barcode}' already exists.");
        }

        if (_categoryRepository != null)
        {
            _ = await _categoryRepository.GetByIdAsync(dto.CategoryId)
                ?? throw new ArgumentException($"Category with ID '{dto.CategoryId}' was not found.");
        }

        if (_supplierRepository != null && dto.SupplierId.HasValue)
        {
            _ = await _supplierRepository.GetByIdAsync(dto.SupplierId.Value)
                ?? throw new ArgumentException($"Supplier with ID '{dto.SupplierId}' was not found.");
        }

        var effectiveTenantId = _currentTenant?.TenantId;
        if (dto.IsReturnable)
        {
            if (!dto.BottleTypeId.HasValue)
                throw new ArgumentException("Bottle type is required for returnable products.");

            var exists = await _bottleTypeRepository.Query()
                .AsNoTracking()
                .AnyAsync(b => b.Id == dto.BottleTypeId.Value, cancellationToken);
            if (!exists)
                throw new ArgumentException($"Bottle type with ID '{dto.BottleTypeId}' was not found.");
        }

        if (dto.Price < 0 || dto.Cost < 0)
            throw new ArgumentException("Price and cost cannot be negative.");

        if (dto.QuantityInStock < 0)
            throw new ArgumentException("Opening stock cannot be negative.");

        if (dto.MaximumStockLevel.HasValue && dto.MaximumStockLevel.Value < dto.MinimumStock)
            throw new ArgumentException("Maximum stock level cannot be less than minimum stock level.");

        string? imageUrl = null;
        if (dto.Image != null)
        {
            imageUrl = await _fileStorageService.SaveProductImageAsync(dto.Image);
        }

        var openingStock = !hasVariants ? Math.Max(0, dto.QuantityInStock) : 0;
        var now = DateTime.UtcNow;

        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = dto.Name.Trim(),
            SKU = sku,
            Barcode = barcode,
            Description = dto.Description ?? string.Empty,
            ImageUrl = imageUrl,
            Price = dto.Price,
            Cost = dto.Cost,
            QuantityInStock = openingStock,
            MinimumStock = Math.Max(0, dto.MinimumStock),
            ReorderLevel = Math.Max(0, dto.ReorderLevel),
            MaximumStockLevel = dto.MaximumStockLevel,
            HasVariants = hasVariants,
            IsActive = dto.IsActive,
            CategoryId = dto.CategoryId,
            SupplierId = dto.SupplierId,
            IsReturnable = dto.IsReturnable,
            BottleTypeId = dto.IsReturnable ? dto.BottleTypeId : null,
            BottleDepositAmount = 0m,
            CreatedAt = now,
            UpdatedAt = now
        };

        var variantImages = BuildVariantImageMap(dto.VariantImages, dto.VariantImageKeys);

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            // Lock and re-read BottleType inside the transaction so concurrent deposit updates cannot be lost
            if (dto.IsReturnable && dto.BottleTypeId.HasValue)
            {
                await _unitOfWork.AcquireBottleTypeLockAsync(effectiveTenantId, dto.BottleTypeId.Value, cancellationToken);
                var currentBottleDeposit = await _bottleTypeRepository.Query()
                    .AsNoTracking()
                    .Where(b => b.Id == dto.BottleTypeId.Value)
                    .Select(b => (decimal?)b.DepositAmount)
                    .FirstOrDefaultAsync(cancellationToken)
                    ?? throw new ArgumentException($"Bottle type with ID '{dto.BottleTypeId}' was not found.");
                product.BottleDepositAmount = Math.Round(currentBottleDeposit, 2);
            }
            else
            {
                product.BottleDepositAmount = 0m;
            }

            await _productRepository.AddAsync(product);

            if (!hasVariants && openingStock > 0)
            {
                Guid? openingBatchId = null;
                var openingUnitCost = Math.Round(product.Cost, 2);
                var openingTotalCost = Math.Round(openingStock * openingUnitCost, 2);
                var tenantId = product.TenantId ?? _currentTenant?.TenantId;

                if (_stockBatchRepository != null)
                {
                    var batch = await Inventory_Management.Application.Services.StockBatchHelper.CreateBatchAsync(
                        _stockBatchRepository,
                        tenantId,
                        product.Id,
                        null,
                        openingStock,
                        openingUnitCost,
                        StockBatchSourceType.OpeningStock,
                        $"OPEN-{product.SKU}",
                        now,
                        notes: $"Opening stock for {product.Name} ({product.SKU})",
                        createdBy: "System");
                    openingBatchId = batch.Id;
                }

                if (_transactionRepository != null)
                {
                    await _transactionRepository.AddAsync(new InventoryTransaction
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ProductId = product.Id,
                        Type = InventoryTransactionType.Adjustment,
                        Quantity = openingStock,
                        PreviousQuantity = 0,
                        NewQuantity = openingStock,
                        UnitCost = openingUnitCost,
                        TotalCost = openingTotalCost,
                        StockBatchId = openingBatchId,
                        ReferenceType = "OpeningStock",
                        Notes = $"Opening stock for {product.Name} ({product.SKU})",
                        CreatedAt = now,
                        CreatedBy = "System"
                    });
                }

                if (_bottleSyncService != null)
                {
                    await _bottleSyncService.ApplyInventoryStockDeltaAsync(
                        product,
                        openingStock,
                        referenceType: "OpeningStock",
                        referenceId: product.Id,
                        notes: $"Opening stock for {product.Name} ({product.SKU})",
                        createdBy: "System",
                        idempotencyKey: $"opening:product:{product.Id}",
                        transactionTypeOverride: BottleTransactionType.Received,
                        cancellationToken: cancellationToken);
                }
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (hasVariants)
            {
                if (_productVariantService == null)
                    throw new InvalidOperationException("Product variant service is not configured.");

                await _productVariantService.SyncProductVariantsAsync(
                    product,
                    variants,
                    variantImages,
                    isNewProduct: true,
                    createdBy: "System",
                    cancellationToken: cancellationToken);
            }
        }, cancellationToken);

        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            _currentTenant?.TenantId ?? product.TenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "New Product Added",
                Message = hasVariants
                    ? $"Product '{product.Name}' (SKU: {product.SKU}) with {variants.Count} variant(s) has been added to the catalog."
                    : $"Product '{product.Name}' (SKU: {product.SKU}) has been added to the catalog.",
                Type = "info",
                Icon = "inventory_2",
                RelatedEntityId = product.Id,
                RelatedEntityType = "Product",
                Link = $"/products/{product.Id}"
            },
            cancellationToken: cancellationToken);

        var loaded = await _productRepository.Query()
            .AsNoTracking()
            .Include(p => p.BottleType)
            .Include(p => p.Variants.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                    .ThenInclude(l => l.VariantAttributeValue!)
                        .ThenInclude(val => val.VariantAttribute)
            .FirstOrDefaultAsync(p => p.Id == product.Id, cancellationToken) ?? product;

        return ProductDtoMapper.MapProduct(loaded);
    }

    private static List<UpsertProductVariantItemDto> ParseVariants(string? variantsJson)
    {
        if (string.IsNullOrWhiteSpace(variantsJson))
            return [];

        try
        {
            return JsonSerializer.Deserialize<List<UpsertProductVariantItemDto>>(
                variantsJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Invalid variants payload: {ex.Message}");
        }
    }

    private static Dictionary<string, IFormFile>? BuildVariantImageMap(
        List<IFormFile>? files,
        List<string>? keys)
    {
        if (files == null || keys == null || files.Count == 0 || keys.Count == 0)
            return null;

        var map = new Dictionary<string, IFormFile>(StringComparer.OrdinalIgnoreCase);
        var count = Math.Min(files.Count, keys.Count);
        for (var i = 0; i < count; i++)
        {
            if (!string.IsNullOrWhiteSpace(keys[i]) && files[i] != null)
            {
                map[keys[i].Trim()] = files[i];
            }
        }
        return map;
    }
}




