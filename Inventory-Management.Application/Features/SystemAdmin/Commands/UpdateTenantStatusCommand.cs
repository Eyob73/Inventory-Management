using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using MediatR;

namespace Inventory_Management.Application.Features.SystemAdmin.Commands;

public record UpdateTenantStatusCommand(Guid Id, TenantStatus Status) : IRequest<bool>;

public class UpdateTenantStatusCommandHandler : IRequestHandler<UpdateTenantStatusCommand, bool>
{
    private readonly IGenericRepository<Tenant> _tenantRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;

    public UpdateTenantStatusCommandHandler(
        IGenericRepository<Tenant> tenantRepository,
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null)
    {
        _tenantRepository = tenantRepository;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
    }

    public async Task<bool> Handle(UpdateTenantStatusCommand request, CancellationToken cancellationToken)
    {
        var tenant = await _tenantRepository.GetByIdAsync(request.Id);
        if (tenant == null) return false;

        var previousStatus = tenant.Status;
        tenant.Status = request.Status;
        tenant.IsActive = request.Status == TenantStatus.Active;
        await _tenantRepository.UpdateAsync(tenant);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (previousStatus != request.Status)
        {
            var type = request.Status == TenantStatus.Active ? "success" : "danger";
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                tenant.Id,
                new[] { "Admin" },
                new NotificationDto
                {
                    TenantId = tenant.Id,
                    Title = "Account Status Changed",
                    Message = $"Company account '{tenant.Name}' status changed from {previousStatus} to {request.Status}.",
                    Type = type,
                    Icon = "settings",
                    RelatedEntityId = tenant.Id,
                    RelatedEntityType = "System",
                    Link = "/settings"
                },
                cancellationToken: cancellationToken);
        }

        return true;
    }
}
