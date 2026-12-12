using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.DTOs.Purchase;
using Inventory_Management.Application.DTOs.PurchaseItem;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

public class PurchaseService : IPurchaseService
{
    private readonly IPurchaseRepository _purchaseRepository;
    private readonly IGenericRepository<PurchaseItem> _purchaseItemRepository;
    private readonly IGenericRepository<Supplier> _supplierRepository;
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;
    private readonly IInventoryService _inventoryService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _bottleInvRepo;
    private readonly IGenericRepository<BottleTransaction> _bottleTxRepo;
    private readonly Inventory_Management.Application.Interfaces.Services.ICurrentTenant _currentTenant;
    private readonly IGenericRepository<Tenant> _tenantRepo;
    private readonly IBackgroundTaskQueue? _taskQueue;

    public PurchaseService(
        IPurchaseRepository purchaseRepository,
        IGenericRepository<PurchaseItem> purchaseItemRepository,
        IGenericRepository<Supplier> supplierRepository,
        IGenericRepository<Product> productRepository,
        IInventoryService inventoryService,
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> bottleInvRepo,
        IGenericRepository<BottleTransaction> bottleTxRepo,
        Inventory_Management.Application.Interfaces.Services.ICurrentTenant currentTenant,
        IGenericRepository<Tenant> tenantRepo,
        IBackgroundTaskQueue? taskQueue = null,
        IGenericRepository<ProductVariant>? variantRepository = null)
    {
        _purchaseRepository = purchaseRepository;
        _purchaseItemRepository = purchaseItemRepository;
        _supplierRepository = supplierRepository;
        _productRepository = productRepository;
        _inventoryService = inventoryService;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _bottleInvRepo = bottleInvRepo;
        _bottleTxRepo = bottleTxRepo;
        _currentTenant = currentTenant;
        _tenantRepo = tenantRepo;
        _taskQueue = taskQueue;
        _variantRepository = variantRepository;
    }

    public async Task<PurchaseDto> GetByIdAsync(Guid id)
    {
        var purchase = await _purchaseRepository.GetWithItemsByIdAsync(id)
            ?? throw new KeyNotFoundException($"Purchase with ID {id} not found.");
        return MapToDto(purchase);
    }

    public async Task<IEnumerable<PurchaseDto>> GetAllAsync()
    {
        var purchases = await _purchaseRepository.Query()
            .AsNoTracking()
            .Include(p => p.Supplier)
            .Include(p => p.PurchaseItems)
                .ThenInclude(i => i.Product)
                .ThenInclude(p => p!.BottleType)
            .Include(p => p.PurchaseItems)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v!.VariantAttributeValues.Where(l => !l.IsDeleted))
                        .ThenInclude(l => l.VariantAttributeValue!)
                            .ThenInclude(val => val.VariantAttribute)
            .OrderByDescending(p => p.PurchaseDate)
            .ToListAsync();

        return purchases.Select(MapToDto);
    }

    public async Task<PurchaseDto> AddAsync(CreatePurchaseDto dto, string? createdBy)
    {
        var lines = await ValidateLines(dto.Items);
        var supplier = await RequireActiveSupplierAsync(dto.SupplierId);

        Purchase? created = null;
        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var purchase = new Purchase
            {
                Id = Guid.NewGuid(),
                PurchaseNumber = await _purchaseRepository.GenerateUniquePurchaseNumberAsync(),
                SupplierId = supplier?.Id,
                PurchaseDate = NormalizeDate(dto.PurchaseDate),
                Status = PurchaseStatus.Draft,
                Notes = dto.Notes?.Trim(),
                CreatedBy = createdBy,
                CreatedAt = DateTime.UtcNow
            };

            ApplyLines(purchase, lines);
            await _purchaseRepository.AddAsync(purchase);
            await _unitOfWork.SaveChangesAsync();
            created = purchase;
        });

        if (created != null)
        {
            var supplierName = supplier?.Name ?? "Unknown Supplier";
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                _currentTenant.TenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "New Purchase",
                    Message = $"A new purchase ({created.PurchaseNumber}) from {supplierName} has been created.",
                    Type = "info",
                    Icon = "local_shipping",
                    RelatedEntityId = created.Id,
                    RelatedEntityType = "Purchase",
                    Link = $"/purchases/{created.Id}"
                });
        }

        return await GetByIdAsync(created!.Id);
    }

    public async Task<PurchaseDto> UpdateAsync(UpdatePurchaseDto dto)
    {
        var lines = await ValidateLines(dto.Items);
        var supplier = await RequireActiveSupplierAsync(dto.SupplierId);

        string purchaseNumber = string.Empty;
        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var purchase = await _purchaseRepository.GetWithItemsByIdAsync(dto.Id)
                ?? throw new KeyNotFoundException($"Purchase with ID {dto.Id} not found.");

            EnsureDraft(purchase, "Only draft purchases can be edited.");

            purchase.SupplierId = supplier?.Id;
            purchase.PurchaseDate = NormalizeDate(dto.PurchaseDate);
            purchase.Notes = dto.Notes?.Trim();
            purchase.UpdatedAt = DateTime.UtcNow;

            foreach (var existing in purchase.PurchaseItems.ToList())
                await _purchaseItemRepository.DeleteAsync(existing.Id);

            purchase.PurchaseItems.Clear();
            ApplyLines(purchase, lines);

            await _purchaseRepository.UpdateAsync(purchase);
            await _unitOfWork.SaveChangesAsync();
            purchaseNumber = purchase.PurchaseNumber;
        });

        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            _currentTenant.TenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "Purchase Updated",
                Message = $"Draft purchase {purchaseNumber} has been updated.",
                Type = "info",
                Icon = "local_shipping",
                RelatedEntityId = dto.Id,
                RelatedEntityType = "Purchase",
                Link = $"/purchases/{dto.Id}"
            });

        return await GetByIdAsync(dto.Id);
    }

    public async Task<PurchaseDto> CompleteAsync(Guid id, string? createdBy)
    {
        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var purchase = await _purchaseRepository.GetWithItemsByIdAsync(id)
                ?? throw new KeyNotFoundException($"Purchase with ID {id} not found.");

            EnsureDraft(purchase, "Only draft purchases can be completed.");

            if (purchase.PurchaseItems.Count == 0)
                throw new InvalidOperationException("A purchase must contain at least one item before it can be completed.");

            if (purchase.SupplierId.HasValue)
                await RequireActiveSupplierAsync(purchase.SupplierId);

            foreach (var item in purchase.PurchaseItems)
            {
                item.TotalCost = item.Quantity * item.UnitCost;
                if (item.ProductVariantId.HasValue)
                {
                    await _inventoryService.IncreaseStockAsync(
                        item.ProductId,
                        item.ProductVariantId,
                        item.Quantity,
                        InventoryTransactionType.Purchase,
                        purchase.Id,
                        "Purchase",
                        $"Purchase {purchase.PurchaseNumber} ({item.VariantName ?? item.VariantSKU})",
                        createdBy);

                    if (_variantRepository != null && item.UnitCost > 0)
                    {
                        var variant = item.ProductVariant ?? await _variantRepository.GetByIdAsync(item.ProductVariantId.Value);
                        if (variant != null)
                        {
                            variant.PurchasePrice = item.UnitCost;
                            variant.UpdatedAt = DateTime.UtcNow;
                            await _variantRepository.UpdateAsync(variant);
                        }
                    }
                }
                else
                {
                    await _inventoryService.IncreaseStockAsync(
                        item.ProductId,
                        item.Quantity,
                        InventoryTransactionType.Purchase,
                        purchase.Id,
                        "Purchase",
                        $"Purchase {purchase.PurchaseNumber}",
                        createdBy);
                }

                var isBottleManagementEnabled = false;
                if (_currentTenant.TenantId.HasValue)
                {
                    var tenant = await _tenantRepo.GetByIdAsync(_currentTenant.TenantId.Value);
                    if (tenant != null)
                    {
                        isBottleManagementEnabled = tenant.EnableBottleManagement;
                    }
                }

                if (isBottleManagementEnabled && item.Product != null && item.Product.IsReturnable && item.Product.BottleTypeId.HasValue)
                {
                    var bInv = await _bottleInvRepo.Query().FirstOrDefaultAsync(x => x.BottleTypeId == item.Product.BottleTypeId.Value);
                    if (bInv == null) throw new InvalidOperationException($"Bottle inventory not found for type {item.Product.BottleTypeId}");

                    if (bInv.EmptyBottles < item.Quantity)
                        throw new InvalidOperationException($"Not enough empty bottles for '{item.Product.Name}'. Required: {item.Quantity}, Available: {bInv.EmptyBottles}. Shortage: {item.Quantity - bInv.EmptyBottles}");

                    bInv.EmptyBottles -= item.Quantity;
                    bInv.FullBottles += item.Quantity;
                    bInv.LastUpdatedAt = DateTime.UtcNow;

                    await _bottleTxRepo.AddAsync(new BottleTransaction
                    {
                        BottleTypeId = item.Product.BottleTypeId.Value,
                        TransactionType = BottleTransactionType.Received,
                        ReferenceType = "Purchase",
                        ReferenceId = purchase.Id,
                        Quantity = item.Quantity,
                        Notes = $"Purchase {purchase.PurchaseNumber}",
                        CreatedBy = createdBy,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }

            purchase.TotalAmount = purchase.PurchaseItems.Sum(i => i.TotalCost);
            purchase.Status = PurchaseStatus.Completed;
            purchase.UpdatedAt = DateTime.UtcNow;

            await _purchaseRepository.UpdateAsync(purchase);
            await _unitOfWork.SaveChangesAsync();
        });

        var result = await GetByIdAsync(id);

        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            _currentTenant.TenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "Purchase Received",
                Message = $"Purchase {result.PurchaseNumber} has been completed and inventory has been updated.",
                Type = "success",
                Icon = "local_shipping",
                RelatedEntityId = id,
                RelatedEntityType = "Purchase",
                Link = $"/purchases/{id}"
            });

        return result;
    }

    public async Task CancelAsync(Guid id, string? createdBy)
    {
        string? cancelledNumber = null;
        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var purchase = await _purchaseRepository.GetWithItemsByIdAsync(id)
                ?? throw new KeyNotFoundException($"Purchase with ID {id} not found.");

            if (purchase.Status == PurchaseStatus.Cancelled)
                throw new InvalidOperationException($"Purchase '{purchase.PurchaseNumber}' is already cancelled.");

            if (purchase.Status == PurchaseStatus.Completed)
            {
                foreach (var item in purchase.PurchaseItems)
                {
                    item.TotalCost = item.Quantity * item.UnitCost;
                    if (item.ProductVariantId.HasValue)
                    {
                        await _inventoryService.DecreaseStockAsync(
                            item.ProductId,
                            item.ProductVariantId,
                            item.Quantity,
                            InventoryTransactionType.PurchaseReversal,
                            purchase.Id,
                            "Purchase Cancelled",
                            $"Cancelled Purchase {purchase.PurchaseNumber} ({item.VariantName ?? item.VariantSKU})",
                            createdBy);
                    }
                    else
                    {
                        await _inventoryService.DecreaseStockAsync(
                            item.ProductId,
                            item.Quantity,
                            InventoryTransactionType.Adjustment,
                            purchase.Id,
                            "Purchase Cancelled",
                            $"Cancelled Purchase {purchase.PurchaseNumber}",
                            createdBy);
                    }

                var isBottleManagementEnabled = false;
                if (_currentTenant.TenantId.HasValue)
                {
                    var tenant = await _tenantRepo.GetByIdAsync(_currentTenant.TenantId.Value);
                    if (tenant != null)
                    {
                        isBottleManagementEnabled = tenant.EnableBottleManagement;
                    }
                }

                if (isBottleManagementEnabled && item.Product != null && item.Product.IsReturnable && item.Product.BottleTypeId.HasValue)
                {
                    var bInv = await _bottleInvRepo.Query().FirstOrDefaultAsync(x => x.BottleTypeId == item.Product.BottleTypeId.Value);
                    if (bInv == null) throw new InvalidOperationException($"Bottle inventory not found for type {item.Product.BottleTypeId}");

                    if (bInv.FullBottles < item.Quantity)
                        throw new InvalidOperationException($"Not enough full bottles to cancel for '{item.Product.Name}'. Required: {item.Quantity}, Available: {bInv.FullBottles}");

                    bInv.EmptyBottles += item.Quantity;
                    bInv.FullBottles -= item.Quantity;
                    bInv.LastUpdatedAt = DateTime.UtcNow;

                    await _bottleTxRepo.AddAsync(new BottleTransaction
                    {
                        BottleTypeId = item.Product.BottleTypeId.Value,
                        TransactionType = BottleTransactionType.Adjustment,
                        ReferenceType = "Purchase Cancelled",
                        ReferenceId = purchase.Id,
                        Quantity = item.Quantity, // might need to be negative depending on how Adjustment is handled, but usually Quantity is absolute
                        Notes = $"Cancelled Purchase {purchase.PurchaseNumber}",
                        CreatedBy = createdBy,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }
            }

            purchase.Status = PurchaseStatus.Cancelled;
            purchase.UpdatedAt = DateTime.UtcNow;
            await _purchaseRepository.UpdateAsync(purchase);
            await _unitOfWork.SaveChangesAsync();
            cancelledNumber = purchase.PurchaseNumber;
        });

        if (cancelledNumber != null)
        {
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                _currentTenant.TenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "Purchase Cancelled",
                    Message = $"Purchase {cancelledNumber} status changed to Cancelled.",
                    Type = "warning",
                    Icon = "local_shipping",
                    RelatedEntityId = id,
                    RelatedEntityType = "Purchase",
                    Link = $"/purchases/{id}"
                });
        }
    }

    public async Task DeleteAsync(Guid id)
    {
        var purchase = await _purchaseRepository.GetWithItemsByIdAsync(id)
            ?? throw new KeyNotFoundException($"Purchase with ID {id} not found.");

        EnsureDraft(purchase, "Only draft purchases can be deleted. Completed purchases are historical records.");

        await _purchaseRepository.DeleteAsync(purchase.Id);
        await _unitOfWork.SaveChangesAsync();
    }

    private async Task<Supplier?> RequireActiveSupplierAsync(Guid? supplierId)
    {
        if (!supplierId.HasValue || supplierId.Value == Guid.Empty)
            return null;

        var supplier = await _supplierRepository.GetByIdAsync(supplierId.Value)
            ?? throw new KeyNotFoundException($"Supplier with ID {supplierId} was not found.");

        if (!supplier.IsActive)
            throw new InvalidOperationException($"Supplier '{supplier.Name}' is inactive and cannot be used for purchases.");

        return supplier;
    }

    private async Task<List<(Product Product, ProductVariant? Variant, PurchaseLineInputDto Line)>> ValidateLines(List<PurchaseLineInputDto> items)
    {
        if (items == null || items.Count == 0)
            throw new ArgumentException("A purchase must contain at least one item.");

        var distinctLines = items
            .Select(i => (i.ProductId, VariantId: i.ProductVariantId ?? Guid.Empty))
            .ToList();
        if (distinctLines.Distinct().Count() != distinctLines.Count)
            throw new ArgumentException("Duplicate product/variant lines are not allowed on a purchase.");

        var validated = new List<(Product, ProductVariant?, PurchaseLineInputDto)>();
        foreach (var line in items)
        {
            if (line.Quantity <= 0)
                throw new ArgumentException("Item quantity must be greater than zero.");

            var product = await _productRepository.GetByIdAsync(line.ProductId)
                ?? throw new KeyNotFoundException($"Product with ID {line.ProductId} was not found.");

            ProductVariant? variant = null;
            if (product.HasVariants)
            {
                if (!line.ProductVariantId.HasValue || line.ProductVariantId.Value == Guid.Empty)
                    throw new ArgumentException($"Product '{product.Name}' requires a specific variant selection.");

                if (_variantRepository == null)
                    throw new InvalidOperationException("Variant repository is not configured.");

                variant = await _variantRepository.Query()
                    .Include(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                        .ThenInclude(l => l.VariantAttributeValue!)
                            .ThenInclude(val => val.VariantAttribute)
                    .FirstOrDefaultAsync(v => v.Id == line.ProductVariantId.Value && v.ProductId == product.Id)
                    ?? throw new KeyNotFoundException($"Variant with ID {line.ProductVariantId} was not found for product '{product.Name}'.");

                if (!variant.IsActive)
                    throw new InvalidOperationException($"Variant '{product.Name} - {variant.Name}' is inactive and cannot be purchased.");
            }
            else if (line.ProductVariantId.HasValue && line.ProductVariantId.Value != Guid.Empty)
            {
                throw new ArgumentException($"Product '{product.Name}' does not support variants.");
            }

            if (line.UnitCost.HasValue && line.UnitCost.Value < 0)
                throw new ArgumentException("Unit cost cannot be negative.");

            if (!line.UnitCost.HasValue && ((variant != null ? (variant.PurchasePrice > 0 ? variant.PurchasePrice : variant.Cost) : product.Cost) < 0))
                throw new InvalidOperationException($"Product '{product.Name}' has an invalid cost.");

            validated.Add((product, variant, line));
        }

        return validated;
    }

    private static void ApplyLines(Purchase purchase, List<(Product Product, ProductVariant? Variant, PurchaseLineInputDto Line)> lines)
    {
        decimal total = 0m;
        foreach (var (product, variant, line) in lines)
        {
            var defaultCost = variant != null
                ? (variant.PurchasePrice > 0 ? variant.PurchasePrice : variant.Cost)
                : product.Cost;
            var unitCost = line.UnitCost ?? defaultCost;
            var totalCost = line.Quantity * unitCost;
            total += totalCost;

            string? attrsJson = null;
            if (variant != null)
            {
                var mappedVariant = ProductDtoMapper.MapVariant(variant);
                attrsJson = ProductDtoMapper.SerializeAttributesSnapshot(mappedVariant.Attributes);
            }

            purchase.PurchaseItems.Add(new PurchaseItem
            {
                Id = Guid.NewGuid(),
                PurchaseId = purchase.Id,
                ProductId = product.Id,
                ProductVariantId = variant?.Id,
                VariantName = variant?.Name,
                VariantSKU = variant?.SKU,
                VariantAttributesJson = attrsJson,
                Quantity = line.Quantity,
                UnitCost = unitCost,
                TotalCost = totalCost
            });
        }

        purchase.TotalAmount = total;
    }

    private static void EnsureDraft(Purchase purchase, string message)
    {
        if (!string.Equals(purchase.Status, PurchaseStatus.Draft, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(message);
    }

    private static DateTime NormalizeDate(DateTime? date)
    {
        var value = date ?? DateTime.UtcNow;
        return value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();
    }

    private static PurchaseDto MapToDto(Purchase p) => new()
    {
        Id = p.Id,
        TenantId = p.TenantId,
        PurchaseNumber = p.PurchaseNumber,
        SupplierId = p.SupplierId,
        SupplierName = p.Supplier?.Name,
        PurchaseDate = p.PurchaseDate,
        TotalAmount = p.TotalAmount,
        Status = p.Status,
        Notes = p.Notes,
        CreatedBy = p.CreatedBy,
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt,
        Items = p.PurchaseItems.Select(i => new PurchaseItemDto
        {
            Id = i.Id,
            TenantId = i.TenantId,
            PurchaseId = i.PurchaseId,
            ProductId = i.ProductId,
            ProductName = i.Product?.Name ?? string.Empty,
            ProductVariantId = i.ProductVariantId,
            VariantName = i.VariantName ?? i.ProductVariant?.Name,
            SKU = !string.IsNullOrWhiteSpace(i.VariantSKU)
                ? i.VariantSKU!
                : (i.ProductVariant?.SKU ?? i.Product?.SKU ?? string.Empty),
            VariantAttributes = i.ProductVariant != null
                ? ProductDtoMapper.MapVariant(i.ProductVariant).Attributes
                : ProductDtoMapper.DeserializeAttributesSnapshot(i.VariantAttributesJson),
            Quantity = i.Quantity,
            IsReturnable = i.Product?.IsReturnable ?? false,
            BottleTypeId = i.Product?.BottleTypeId,
            BottleTypeName = i.Product?.BottleType?.Name,
            UnitCost = i.UnitCost,
            TotalCost = i.TotalCost
        }).ToList()
    };
}





