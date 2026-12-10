using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.DTOs.Settings;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;

namespace Inventory_Management.Application.Features.Settings.Commands;

public record UpdatePosPaymentVerificationSettingCommand(Guid TenantId, bool Enabled) : IRequest<PosPaymentVerificationSettingDto>;

public class UpdatePosPaymentVerificationSettingCommandHandler : IRequestHandler<UpdatePosPaymentVerificationSettingCommand, PosPaymentVerificationSettingDto>
{
    private readonly IGenericRepository<Tenant> _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;

    public UpdatePosPaymentVerificationSettingCommandHandler(
        IGenericRepository<Tenant> repository,
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
    }

    public async Task<PosPaymentVerificationSettingDto> Handle(UpdatePosPaymentVerificationSettingCommand request, CancellationToken cancellationToken)
    {
        var tenant = await _repository.GetByIdAsync(request.TenantId);
        if (tenant == null)
            throw new KeyNotFoundException($"Tenant with ID {request.TenantId} not found.");

        tenant.PosPaymentVerificationEnabled = request.Enabled;

        await _repository.UpdateAsync(tenant);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            tenant.Id,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                TenantId = tenant.Id,
                Title = "Payment Verification Setting Updated",
                Message = $"POS electronic payment verification was {(request.Enabled ? "enabled" : "disabled")}.",
                Type = "info",
                Icon = "settings",
                RelatedEntityId = tenant.Id,
                RelatedEntityType = "System",
                Link = "/settings"
            },
            cancellationToken: cancellationToken);

        return new PosPaymentVerificationSettingDto
        {
            Enabled = tenant.PosPaymentVerificationEnabled
        };
    }
}
