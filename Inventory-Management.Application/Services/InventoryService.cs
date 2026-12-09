using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Inventory;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory_Management.Application.Services;

public class InventoryService : IInventoryService
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<InventoryTransaction> _transactionRepository;
    private readonly IGenericRepository<Tenant> _tenantRepository;
    private readonly ICurrentTenant _currentTenant;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IBackgroundTaskQueue _taskQueue;

    public InventoryService(
        IGenericRepository<Product> productRepository,
        IGenericRepository<InventoryTransaction> transactionRepository,
        IGenericRepository<Tenant> tenantRepository,
        ICurrentTenant currentTenant,
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IBackgroundTaskQueue taskQueue)
    {
        _productRepository = productRepository;
        _transactionRepository = transactionRepository;
        _tenantRepository = tenantRepository;
        _currentTenant = currentTenant;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
    }

    public Task IncreaseStockAsync(
        Guid productId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity to increase must be greater than zero.");

        return ApplyAsync(productId, quantity, type, referenceId, referenceType, notes, createdBy);
    }

    public Task DecreaseStockAsync(
        Guid productId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity to decrease must be greater than zero.");

        return ApplyAsync(productId, -quantity, type, referenceId, referenceType, notes, createdBy);
    }

    public async Task AdjustStockAsync(Guid productId, int delta, string? notes, string? createdBy)
    {
        if (delta == 0)
            throw new ArgumentException("Adjustment quantity cannot be zero.");

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            await ApplyAsync(productId, delta, InventoryTransactionType.Adjustment, null, "Adjustment", notes, createdBy);
            await _unitOfWork.SaveChangesAsync();
        });
    }

    public async Task<PagedResponse<InventoryTransactionDto>> GetTransactionsAsync(InventoryTransactionFilterDto filter)
    {
        var page = Math.Max(1, filter.PageIndex);
        var pageSize = Math.Clamp(filter.PageSize <= 0 ? 20 : filter.PageSize, 1, 100);

        var query = _transactionRepository.Query()
            .AsNoTracking()
            .Include(t => t.Product)
            .AsQueryable();

        if (filter.ProductId.HasValue && filter.ProductId != Guid.Empty)
            query = query.Where(t => t.ProductId == filter.ProductId.Value);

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
                || (t.Notes != null && t.Notes.ToLower().Contains(term))
                || (t.ReferenceType != null && t.ReferenceType.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(t => t.CreatedAt)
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

        var recent = await _transactionRepository.Query()
            .AsNoTracking()
            .Include(t => t.Product)
            .Where(t => t.ProductId == productId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(10)
            .ToListAsync();

        return new ProductStockDto
        {
            ProductId = product.Id,
            ProductName = product.Name,
            SKU = product.SKU,
            QuantityInStock = product.QuantityInStock,
            MinimumStock = product.MinimumStock,
            RecentTransactions = recent.Select(MapTransaction).ToList()
        };
    }

    private async Task ApplyAsync(
        Guid productId,
        int delta,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy)
    {
        var product = await _productRepository.GetByIdAsync(productId)
            ?? throw new KeyNotFoundException($"Product with ID {productId} was not found.");

        var previous = product.QuantityInStock;
        var next = previous + delta;

        if (next < 0)
        {
            throw new InvalidOperationException(
                $"Insufficient stock for product '{product.Name}'. Available: {previous}, requested change: {delta}.");
        }

        product.QuantityInStock = next;
        product.UpdatedAt = DateTime.UtcNow;
        await _productRepository.UpdateAsync(product);

        await _transactionRepository.AddAsync(new InventoryTransaction
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Type = type,
            Quantity = delta,
            PreviousQuantity = previous,
            NewQuantity = next,
            ReferenceId = referenceId,
            ReferenceType = referenceType,
            Notes = notes,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = createdBy
        });

        // Notifications
        int threshold = product.MinimumStock;
        if (threshold == 0 && _currentTenant.TenantId.HasValue)
        {
            var tenant = await _tenantRepository.GetByIdAsync(_currentTenant.TenantId.Value);
            if (tenant != null)
                threshold = tenant.LowStockThreshold;
        }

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
                    Message = $"{product.Name} is currently out of stock.",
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
                    Message = $"{product.Name} is running low. Current stock: {next}.",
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
                    Message = $"{product.Name} stock replenished to {next} unit(s).",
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
                    Message = $"{product.Name} stock adjusted by {signedDelta} (new stock: {next}).",
                    Type = "info",
                    Icon = "inventory_2",
                    RelatedEntityId = product.Id,
                    RelatedEntityType = "Product",
                    Link = $"/products/{product.Id}"
                });
        }
    }

    private static InventoryTransactionDto MapTransaction(InventoryTransaction t) => new()
    {
        Id = t.Id,
        TenantId = t.TenantId,
        ProductId = t.ProductId,
        ProductName = t.Product?.Name ?? string.Empty,
        SKU = t.Product?.SKU ?? string.Empty,
        Type = t.Type.ToString(),
        Quantity = t.Quantity,
        PreviousQuantity = t.PreviousQuantity,
        NewQuantity = t.NewQuantity,
        ReferenceId = t.ReferenceId,
        ReferenceType = t.ReferenceType,
        Notes = t.Notes,
        CreatedAt = t.CreatedAt,
        CreatedBy = t.CreatedBy
    };
}
