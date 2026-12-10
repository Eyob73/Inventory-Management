using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.CustomerBottles.Commands;

public class ReturnBottleCommand : IRequest<bool>
{
    public Guid? CustomerId { get; set; }
    public Guid BottleTypeId { get; set; }
    public int Quantity { get; set; }
    public decimal RefundAmount { get; set; }
    public string User { get; set; } = string.Empty;
}

public class ReturnBottleCommandHandler : IRequestHandler<ReturnBottleCommand, bool>
{
    private readonly IGenericRepository<CustomerBottleBalance> _balRepo;
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _invRepo;
    private readonly IGenericRepository<BottleTransaction> _txRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ICurrentTenant? _currentTenant;

    public ReturnBottleCommandHandler(
        IGenericRepository<CustomerBottleBalance> balRepo,
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> invRepo,
        IGenericRepository<BottleTransaction> txRepo,
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        ICurrentTenant? currentTenant = null)
    {
        _balRepo = balRepo;
        _invRepo = invRepo;
        _txRepo = txRepo;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
    }

    public async Task<bool> Handle(ReturnBottleCommand request, CancellationToken cancellationToken)
    {
        var balance = await _balRepo.Query()
            .FirstOrDefaultAsync(x => x.CustomerId == request.CustomerId && x.BottleTypeId == request.BottleTypeId, cancellationToken);
            
        if (balance == null || balance.Balance < request.Quantity)
        {
            throw new InvalidOperationException("Customer does not have enough bottles to return.");
        }

        balance.Balance -= request.Quantity;
        balance.TotalDeposit -= request.RefundAmount;
        balance.LastUpdatedAt = DateTime.UtcNow;

        var inventory = await _invRepo.Query().FirstOrDefaultAsync(x => x.BottleTypeId == request.BottleTypeId, cancellationToken);
        if (inventory != null)
        {
            inventory.WithCustomers -= request.Quantity;
            inventory.EmptyBottles += request.Quantity;
            inventory.LastUpdatedAt = DateTime.UtcNow;
        }

        await _txRepo.AddAsync(new BottleTransaction
        {
            BottleTypeId = request.BottleTypeId,
            CustomerId = request.CustomerId,
            TransactionType = BottleTransactionType.Returned,
            Quantity = request.Quantity,
            DepositAmount = request.RefundAmount * -1, // Negative because refunding
            CreatedBy = request.User,
            CreatedAt = DateTime.UtcNow
        });

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var tenantId = _currentTenant?.TenantId ?? balance.TenantId;
        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            tenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "Bottle Return Processed",
                Message = $"Returned {request.Quantity} bottle(s) (refund {request.RefundAmount:N2} ETB). Remaining customer balance: {balance.Balance}.",
                Type = "success",
                Icon = "liquor",
                RelatedEntityId = request.CustomerId,
                RelatedEntityType = request.CustomerId.HasValue ? "Customer" : "BottleTransaction",
                Link = request.CustomerId.HasValue ? $"/customers/{request.CustomerId}" : "/bottles/transactions"
            },
            cancellationToken: cancellationToken);

        return true;
    }
}
