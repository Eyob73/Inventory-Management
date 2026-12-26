using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.Sales.Commands;

public class ProcessSaleBottleItem
{
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
    public bool IsBottleExchange { get; set; }
    public decimal BottleDepositAmount { get; set; }
}

public class ProcessSaleBottlesCommand : IRequest<bool>
{
    public Guid SaleId { get; set; }
    public Guid? CustomerId { get; set; }
    public string User { get; set; } = string.Empty;
    public decimal AdditionalBottleDeposit { get; set; }
    public List<ProcessSaleBottleItem> Items { get; set; } = new();
}

public class ProcessSaleBottlesCommandHandler : IRequestHandler<ProcessSaleBottlesCommand, bool>
{
    private readonly IGenericRepository<Product> _prodRepo;
    private readonly IGenericRepository<CustomerBottleBalance> _balRepo;
    private readonly IBottleInventorySyncService _bottleSyncService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly Inventory_Management.Application.Interfaces.Services.ICurrentTenant _currentTenant;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;

    public ProcessSaleBottlesCommandHandler(
        IGenericRepository<Product> prodRepo,
        IGenericRepository<CustomerBottleBalance> balRepo,
        IBottleInventorySyncService bottleSyncService,
        IUnitOfWork unitOfWork,
        Inventory_Management.Application.Interfaces.Services.ICurrentTenant currentTenant,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null)
    {
        _prodRepo = prodRepo;
        _balRepo = balRepo;
        _bottleSyncService = bottleSyncService;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
    }

    public async Task<bool> Handle(ProcessSaleBottlesCommand request, CancellationToken cancellationToken)
    {
        if (!await _bottleSyncService.IsEnabledForTenantAsync(_currentTenant.TenantId, cancellationToken))
        {
            return true;
        }

        var productIds = request.Items.Select(x => x.ProductId).Distinct().ToList();
        var products = await _prodRepo.Query()
            .Include(x => x.BottleType)
            .Where(x => productIds.Contains(x.Id))
            .ToListAsync(cancellationToken);

        var exchangedCount = 0;
        var issuedCount = 0;
        var remainingAdditional = Math.Max(0m, request.AdditionalBottleDeposit);
        Guid? lastBottleTypeId = null;

        var indexedItems = request.Items
            .Select((item, idx) => (Item: item, Index: idx, Product: products.FirstOrDefault(x => x.Id == item.ProductId)))
            .Where(x => x.Product != null && x.Product.IsReturnable && x.Product.BottleTypeId.HasValue)
            .OrderBy(x => x.Product!.BottleTypeId!.Value)
            .ThenBy(x => x.Index)
            .ToList();

        foreach (var entry in indexedItems)
        {
            var item = entry.Item;
            var product = entry.Product!;
            var i = entry.Index;

            var additionalForItem = (!item.IsBottleExchange && remainingAdditional > 0) ? remainingAdditional : 0m;
            if (additionalForItem > 0)
            {
                remainingAdditional = 0m;
            }

            var effectiveUnitDeposit = product.BottleType != null && !product.BottleType.IsDeleted
                ? Math.Round(Math.Max(0m, product.BottleType.DepositAmount), 2)
                : Math.Round(Math.Max(0m, product.BottleDepositAmount), 2);

            var res = await _bottleSyncService.ApplySaleItemOutAsync(
                _currentTenant.TenantId,
                product,
                item.Quantity,
                item.IsBottleExchange,
                effectiveUnitDeposit,
                additionalForItem,
                request.CustomerId,
                request.SaleId,
                notes: $"Sale item ({product.Name})",
                createdBy: request.User,
                idempotencyKey: $"sale:{request.SaleId}:item:{i}",
                cancellationToken: cancellationToken);

            if (res == null || res.SkippedAsDuplicate) continue;

            if (item.IsBottleExchange)
            {
                exchangedCount += item.Quantity;
            }
            else
            {
                issuedCount += item.Quantity;
                lastBottleTypeId = product.BottleTypeId!.Value;
            }
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var lastUpdatedCustomerBalance = 0;
        if (lastBottleTypeId.HasValue)
        {
            var balance = await _balRepo.Query()
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.CustomerId == request.CustomerId && x.BottleTypeId == lastBottleTypeId.Value, cancellationToken);
            lastUpdatedCustomerBalance = balance?.Balance ?? 0;
        }

        if (issuedCount > 0 || exchangedCount > 0)
        {
            var title = issuedCount > 0 && request.CustomerId.HasValue
                ? "Customer Bottle Balance Updated"
                : "Bottle Transaction";
            var summary = issuedCount > 0 && request.CustomerId.HasValue
                ? $"Issued {issuedCount} bottle(s) on sale; customer bottle balance is now {lastUpdatedCustomerBalance}."
                : $"Processed {exchangedCount} exchanged and {issuedCount} issued returnable bottle(s).";

            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                _currentTenant.TenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = title,
                    Message = summary,
                    Type = "info",
                    Icon = "liquor",
                    RelatedEntityId = request.CustomerId ?? request.SaleId,
                    RelatedEntityType = request.CustomerId.HasValue ? "Customer" : "BottleTransaction",
                    Link = request.CustomerId.HasValue ? $"/customers/{request.CustomerId}" : "/bottles/transactions"
                },
                cancellationToken: cancellationToken);
        }

        return true;
    }
}
