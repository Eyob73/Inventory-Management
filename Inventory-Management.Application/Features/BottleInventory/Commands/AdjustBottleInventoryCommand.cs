using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleInventory.Commands;

public enum BottleAdjustmentType
{
    Damaged,
    Lost,
    Found,
    Correction
}

public class AdjustBottleInventoryCommand : IRequest<bool>
{
    public Guid BottleTypeId { get; set; }
    public BottleAdjustmentType AdjustmentType { get; set; }
    public int Quantity { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string User { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
}

public class AdjustBottleInventoryCommandHandler : IRequestHandler<AdjustBottleInventoryCommand, bool>
{
    private readonly IBottleInventorySyncService _bottleSyncService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ICurrentTenant? _currentTenant;

    public AdjustBottleInventoryCommandHandler(
        IBottleInventorySyncService bottleSyncService,
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        ICurrentTenant? currentTenant = null)
    {
        _bottleSyncService = bottleSyncService;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
    }

    public async Task<bool> Handle(AdjustBottleInventoryCommand request, CancellationToken cancellationToken)
    {
        BottleSyncResult? result = null;

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            result = await _bottleSyncService.ApplyEmptyBottleAdjustmentAsync(
                _currentTenant?.TenantId,
                request.BottleTypeId,
                request.AdjustmentType.ToString(),
                request.Quantity,
                request.Reason,
                request.User,
                request.IdempotencyKey,
                cancellationToken);

            if (result != null && !result.SkippedAsDuplicate)
            {
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
        }, cancellationToken);

        if (result == null) return false;
        if (result.SkippedAsDuplicate) return true;

        var isLoss = request.AdjustmentType is BottleAdjustmentType.Damaged or BottleAdjustmentType.Lost;
        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            _currentTenant?.TenantId ?? result.Transaction?.TenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "Bottle Transaction",
                Message = $"Bottle inventory adjusted ({request.AdjustmentType}): {request.Quantity} unit(s). {request.Reason}".Trim(),
                Type = isLoss ? "warning" : "info",
                Icon = "liquor",
                RelatedEntityId = result.Transaction?.Id ?? request.BottleTypeId,
                RelatedEntityType = "BottleTransaction",
                Link = "/bottles/transactions"
            },
            cancellationToken: cancellationToken);

        return true;
    }
}
