using System.Text.Json;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.Products.Commands;

public record UpdateProductCommand(UpdateProductDto Dto, string? PerformedBy = null) : IRequest<ProductDto>;

public class UpdateProductCommandHandler : IRequestHandler<UpdateProductCommand, ProductDto>
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<BottleType> _bottleTypeRepository;
    private readonly IGenericRepository<Category>? _categoryRepository;
    private readonly IGenericRepository<Supplier>? _supplierRepository;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;
    private readonly IProductVariantService? _productVariantService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IFileStorageService _fileStorageService;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ICurrentTenant? _currentTenant;

    public UpdateProductCommandHandler(
        IGenericRepository<Product> productRepository,
        IGenericRepository<BottleType> bottleTypeRepository,
        IUnitOfWork unitOfWork,
        IFileStorageService fileStorageService,
        IGenericRepository<Category>? categoryRepository = null,
        IGenericRepository<Supplier>? supplierRepository = null,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        ICurrentTenant? currentTenant = null,
        IProductVariantService? productVariantService = null,
        IGenericRepository<ProductVariant>? variantRepository = null)
    {
        _productRepository = productRepository;
        _bottleTypeRepository = bottleTypeRepository;
        _unitOfWork = unitOfWork;
        _fileStorageService = fileStorageService;
        _categoryRepository = categoryRepository;
        _supplierRepository = supplierRepository;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
        _productVariantService = productVariantService;
        _variantRepository = variantRepository;
    }

    public async Task<ProductDto> Handle(UpdateProductCommand command, CancellationToken cancellationToken)
    {
        var dto = command.Dto;
        var product = await _productRepository.GetByIdAsync(dto.Id)
            ?? throw new KeyNotFoundException($"Product with ID {dto.Id} not found.");

        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new ArgumentException("Name is required.");

        if (string.IsNullOrWhiteSpace(dto.SKU))
            throw new ArgumentException("SKU is required.");

        var sku = dto.SKU.Trim();
        var lowerSku = sku.ToLowerInvariant();
        var skuTaken = await _productRepository.Query()
            .AnyAsync(p => p.Id != dto.Id && p.SKU.ToLower() == lowerSku, cancellationToken);
        var skuTakenOnVariant = _variantRepository != null && await _variantRepository.Query()
            .AnyAsync(v => v.SKU.ToLower() == lowerSku, cancellationToken);
        if (skuTaken || skuTakenOnVariant)
            throw new ArgumentException($"SKU '{sku}' is already in use by another product or variant.");

        string? barcode = string.IsNullOrWhiteSpace(dto.Barcode) ? null : dto.Barcode.Trim();
        if (barcode != null)
        {
            var lowerBarcode = barcode.ToLowerInvariant();
            var barcodeTaken = await _productRepository.Query()
                .AnyAsync(p => p.Id != dto.Id && p.Barcode != null && p.Barcode.ToLower() == lowerBarcode, cancellationToken);
            var barcodeTakenOnVariant = _variantRepository != null && await _variantRepository.Query()
                .AnyAsync(v => v.Barcode != null && v.Barcode.ToLower() == lowerBarcode, cancellationToken);
            if (barcodeTaken || barcodeTakenOnVariant)
                throw new ArgumentException($"Barcode '{barcode}' is already in use by another product or variant.");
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

        if (dto.MaximumStockLevel.HasValue && dto.MaximumStockLevel.Value < dto.MinimumStock)
            throw new ArgumentException("Maximum stock level cannot be less than minimum stock level.");

        var previousMinStock = product.MinimumStock;
        var parsedVariants = dto.VariantsJson != null ? ParseVariants(dto.VariantsJson) : null;
        var variantImages = BuildVariantImageMap(dto.VariantImages, dto.VariantImageKeys);

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            if (dto.Image != null)
            {
                product.ImageUrl = await _fileStorageService.SaveProductImageAsync(dto.Image, product.ImageUrl);
            }
            else if (dto.RemoveImage && !string.IsNullOrEmpty(product.ImageUrl))
            {
                _fileStorageService.DeleteProductImage(product.ImageUrl);
                product.ImageUrl = null;
            }

            product.Name = dto.Name.Trim();
            product.SKU = sku;
            product.Barcode = barcode;
            product.Description = dto.Description ?? string.Empty;
            product.Price = dto.Price;
            product.Cost = dto.Cost;
            product.MinimumStock = Math.Max(0, dto.MinimumStock);
            product.ReorderLevel = Math.Max(0, dto.ReorderLevel);
            product.MaximumStockLevel = dto.MaximumStockLevel;
            product.HasVariants = dto.HasVariants;
            product.IsActive = dto.IsActive;
            product.CategoryId = dto.CategoryId;
            product.SupplierId = dto.SupplierId;
            decimal depositAmount = 0m;
            if (dto.IsReturnable && dto.BottleTypeId.HasValue)
            {
                await _unitOfWork.AcquireBottleTypeLockAsync(
                    _currentTenant?.TenantId ?? product.TenantId,
                    dto.BottleTypeId.Value,
                    cancellationToken);
                var currentBottleDeposit = await _bottleTypeRepository.Query()
                    .AsNoTracking()
                    .Where(b => b.Id == dto.BottleTypeId.Value)
                    .Select(b => (decimal?)b.DepositAmount)
                    .FirstOrDefaultAsync(cancellationToken)
                    ?? throw new ArgumentException($"Bottle type with ID '{dto.BottleTypeId}' was not found.");
                depositAmount = Math.Round(currentBottleDeposit, 2);
            }

            product.IsReturnable = dto.IsReturnable;
            product.BottleTypeId = dto.IsReturnable ? dto.BottleTypeId : null;
            product.BottleDepositAmount = depositAmount;
            product.UpdatedAt = DateTime.UtcNow;

            await _productRepository.UpdateAsync(product);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (!dto.HasVariants || parsedVariants != null)
            {
                if (_productVariantService != null)
                {
                    await _productVariantService.SyncProductVariantsAsync(
                        product,
                        parsedVariants ?? [],
                        variantImages,
                        isNewProduct: false,
                        createdBy: command.PerformedBy ?? "System",
                        cancellationToken: cancellationToken);
                }
            }
        }, cancellationToken);

        var tenantId = _currentTenant?.TenantId ?? product.TenantId;
        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            tenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "Inventory Updated",
                Message = $"Product '{product.Name}' (SKU: {product.SKU}) details were updated.",
                Type = "info",
                Icon = "inventory_2",
                RelatedEntityId = product.Id,
                RelatedEntityType = "Product",
                Link = $"/products/{product.Id}"
            },
            cancellationToken: cancellationToken);

        if (!product.HasVariants && product.MinimumStock > previousMinStock && product.QuantityInStock > 0 && product.QuantityInStock <= product.MinimumStock)
        {
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                tenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "Low Stock Alert",
                    Message = $"{product.Name} is below updated minimum stock ({product.QuantityInStock}/{product.MinimumStock}).",
                    Type = "warning",
                    Icon = "warning_amber",
                    RelatedEntityId = product.Id,
                    RelatedEntityType = "Product",
                    Link = $"/products/{product.Id}"
                },
                cancellationToken: cancellationToken);
        }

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

    private static List<UpsertProductVariantItemDto> ParseVariants(string variantsJson)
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



