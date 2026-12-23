using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Features.BottleInventory.DTOs;
using Inventory_Management.Application.Features.BottleInventory.Queries;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleInventory.Commands;

public class DecreaseFullBottlesCommand : IRequest<BottleInventoryDto>
{
    public Guid? BottleTypeId { get; set; }
    public Guid? ProductId { get; set; }
    public int Quantity { get; set; }
    public string? Notes { get; set; }
    public string User { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
}

public class DecreaseFullBottlesCommandHandler : IRequestHandler<DecreaseFullBottlesCommand, BottleInventoryDto>
{
    private readonly IBottleInventorySyncService _bottleSyncService;
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _invRepo;
    private readonly IGenericRepository<Product> _productRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ICurrentTenant? _currentTenant;

    public DecreaseFullBottlesCommandHandler(
        IBottleInventorySyncService bottleSyncService,
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> invRepo,
        IGenericRepository<Product> productRepo,
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        ICurrentTenant? currentTenant = null)
    {
        _bottleSyncService = bottleSyncService;
        _invRepo = invRepo;
        _productRepo = productRepo;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
    }

    public async Task<BottleInventoryDto> Handle(DecreaseFullBottlesCommand request, CancellationToken cancellationToken)
    {
        var tenantId = _currentTenant?.TenantId;
        BottleSyncResult? result = null;

        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async () =>
            {
                result = await _bottleSyncService.DecreaseFullBottlesAsync(
                    tenantId,
                    request.BottleTypeId,
                    request.ProductId,
                    request.Quantity,
                    request.Notes,
                    request.User,
                    request.IdempotencyKey,
                    cancellationToken);

                if (!result.SkippedAsDuplicate)
                {
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                }
            }, cancellationToken);
        }
        catch (DbUpdateException)
        {
            if (string.IsNullOrWhiteSpace(request.IdempotencyKey)
                || !await _bottleSyncService.HasTransactionWithIdempotencyKeyAsync(tenantId, request.IdempotencyKey, cancellationToken))
            {
                throw;
            }
            // Duplicate concurrent retry with the same idempotency key; return current state without double-applying.
            result = new BottleSyncResult(request.BottleTypeId ?? Guid.Empty, 0, 0, 0, 0, null, SkippedAsDuplicate: true);
        }

        var resolvedBottleTypeId = result?.BottleTypeId ?? request.BottleTypeId ?? Guid.Empty;
        if (resolvedBottleTypeId == Guid.Empty && request.ProductId.HasValue)
        {
            resolvedBottleTypeId = await _productRepo.Query()
                .AsNoTracking()
                .Where(p => p.Id == request.ProductId.Value)
                .Select(p => p.BottleTypeId ?? Guid.Empty)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var updatedInventory = await _invRepo.Query()
            .Include(x => x.BottleType)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.BottleTypeId == resolvedBottleTypeId, cancellationToken)
            ?? throw new InvalidOperationException("Bottle inventory record could not be loaded after update.");

        if (result != null && !result.SkippedAsDuplicate)
        {
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                tenantId ?? result.Transaction?.TenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "Full Bottles Decreased",
                    Message = result.Transaction?.Notes ?? $"Decreased {request.Quantity} full bottle(s).",
                    Type = "warning",
                    Icon = "liquor",
                    RelatedEntityId = result.Transaction?.Id ?? updatedInventory.BottleTypeId,
                    RelatedEntityType = "BottleTransaction",
                    Link = "/bottles/transactions"
                },
                cancellationToken: cancellationToken);
        }

        var mapped = await BottleInventoryProjection.MapAsync([updatedInventory], _productRepo, cancellationToken);
        return mapped[0];
    }
}
