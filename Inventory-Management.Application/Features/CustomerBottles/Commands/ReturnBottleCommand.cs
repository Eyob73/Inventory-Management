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
    public string? IdempotencyKey { get; set; }
}

public class ReturnBottleCommandHandler : IRequestHandler<ReturnBottleCommand, bool>
{
    private readonly IBottleInventorySyncService _bottleSyncService;
    private readonly IGenericRepository<CustomerBottleBalance> _balRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ICurrentTenant? _currentTenant;

    public ReturnBottleCommandHandler(
        IBottleInventorySyncService bottleSyncService,
        IGenericRepository<CustomerBottleBalance> balRepo,
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        ICurrentTenant? currentTenant = null)
    {
        _bottleSyncService = bottleSyncService;
        _balRepo = balRepo;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
    }

    public async Task<bool> Handle(ReturnBottleCommand request, CancellationToken cancellationToken)
    {
        BottleSyncResult? result = null;
        int remainingBalance = 0;

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            result = await _bottleSyncService.ApplyCustomerBottleReturnAsync(
                _currentTenant?.TenantId,
                request.CustomerId,
                request.BottleTypeId,
                request.Quantity,
                request.RefundAmount,
                request.User,
                request.IdempotencyKey,
                cancellationToken);

            if (!result.SkippedAsDuplicate)
            {
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                var balance = await _balRepo.Query()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.CustomerId == request.CustomerId && x.BottleTypeId == request.BottleTypeId, cancellationToken);
                remainingBalance = balance?.Balance ?? 0;
            }
        }, cancellationToken);

        if (result == null || result.SkippedAsDuplicate)
            return true;

        var tenantId = _currentTenant?.TenantId ?? result.Transaction?.TenantId;
        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            tenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "Bottle Return Processed",
                Message = $"Returned {request.Quantity} bottle(s) (refund {request.RefundAmount:N2} ETB). Remaining customer balance: {remainingBalance}.",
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
