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
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _invRepo;
    private readonly IGenericRepository<BottleTransaction> _txRepo;
    private readonly IGenericRepository<CustomerBottleBalance> _balRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly Inventory_Management.Application.Interfaces.Services.ICurrentTenant _currentTenant;
    private readonly IGenericRepository<Tenant> _tenantRepo;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;

    public ProcessSaleBottlesCommandHandler(
        IGenericRepository<Product> prodRepo,
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> invRepo,
        IGenericRepository<BottleTransaction> txRepo,
        IGenericRepository<CustomerBottleBalance> balRepo,
        IUnitOfWork unitOfWork,
        Inventory_Management.Application.Interfaces.Services.ICurrentTenant currentTenant,
        IGenericRepository<Tenant> tenantRepo,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null)
    {
        _prodRepo = prodRepo;
        _invRepo = invRepo;
        _txRepo = txRepo;
        _balRepo = balRepo;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
        _tenantRepo = tenantRepo;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
    }

    public async Task<bool> Handle(ProcessSaleBottlesCommand request, CancellationToken cancellationToken)
    {
        if (_currentTenant.TenantId.HasValue)
        {
            var tenant = await _tenantRepo.GetByIdAsync(_currentTenant.TenantId.Value);
            if (tenant != null && !tenant.EnableBottleManagement)
            {
                return true;
            }
        }

        var productIds = request.Items.Select(x => x.ProductId).Distinct().ToList();
        var products = await _prodRepo.Query().Where(x => productIds.Contains(x.Id)).ToListAsync(cancellationToken);

        var exchangedCount = 0;
        var issuedCount = 0;
        var lastUpdatedCustomerBalance = 0;

        foreach (var item in request.Items)
        {
            var product = products.FirstOrDefault(x => x.Id == item.ProductId);
            if (product == null || !product.BottleTypeId.HasValue) continue;

            var bottleTypeId = product.BottleTypeId.Value;
            var inventory = await _invRepo.Query().FirstOrDefaultAsync(x => x.BottleTypeId == bottleTypeId, cancellationToken);
            if (inventory == null)
            {
                inventory = new Inventory_Management.Domain.Entities.BottleInventory { BottleTypeId = bottleTypeId };
                await _invRepo.AddAsync(inventory);
            }

            // Decrease full bottles for every sale of returnable drink
            inventory.FullBottles -= item.Quantity;

            if (item.IsBottleExchange)
            {
                // Customer provided empty bottles in exchange
                inventory.EmptyBottles += item.Quantity;
                exchangedCount += item.Quantity;

                await _txRepo.AddAsync(new BottleTransaction
                {
                    BottleTypeId = bottleTypeId,
                    CustomerId = request.CustomerId,
                    TransactionType = BottleTransactionType.Exchanged,
                    Quantity = item.Quantity,
                    ReferenceType = "Sale",
                    ReferenceId = request.SaleId,
                    CreatedBy = request.User,
                    CreatedAt = DateTime.UtcNow
                });
            }
            else
            {
                // Customer took bottles and paid deposit
                inventory.WithCustomers += item.Quantity;
                issuedCount += item.Quantity;

                var balance = await _balRepo.Query().FirstOrDefaultAsync(x => x.CustomerId == request.CustomerId && x.BottleTypeId == bottleTypeId, cancellationToken);
                if (balance == null)
                {
                    balance = new CustomerBottleBalance { CustomerId = request.CustomerId, BottleTypeId = bottleTypeId };
                    await _balRepo.AddAsync(balance);
                }
                balance.Balance += item.Quantity;

                decimal itemTotalDeposit = (item.Quantity * item.BottleDepositAmount);
                if (request.AdditionalBottleDeposit > 0)
                {
                    itemTotalDeposit += request.AdditionalBottleDeposit;
                    request.AdditionalBottleDeposit = 0; // Only add to the first applicable item
                }

                balance.TotalDeposit += itemTotalDeposit;
                balance.LastUpdatedAt = DateTime.UtcNow;
                lastUpdatedCustomerBalance = balance.Balance;

                await _txRepo.AddAsync(new BottleTransaction
                {
                    BottleTypeId = bottleTypeId,
                    CustomerId = request.CustomerId,
                    TransactionType = BottleTransactionType.Issued,
                    Quantity = item.Quantity,
                    DepositAmount = itemTotalDeposit, // Store total deposit amount including additional
                    ReferenceType = "Sale",
                    ReferenceId = request.SaleId,
                    CreatedBy = request.User,
                    CreatedAt = DateTime.UtcNow
                });
            }

            inventory.LastUpdatedAt = DateTime.UtcNow;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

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
