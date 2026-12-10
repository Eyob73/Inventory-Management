using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.DTOs.Tenant;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;

namespace Inventory_Management.Application.Features.Tenants.Commands;

public record UpdateMyTenantCommand(Guid TenantId, UpdateMyTenantDto Dto) : IRequest<TenantDto>;

public class UpdateMyTenantCommandHandler : IRequestHandler<UpdateMyTenantCommand, TenantDto>
{
    private readonly IGenericRepository<Tenant> _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;

    public UpdateMyTenantCommandHandler(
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

    public async Task<TenantDto> Handle(UpdateMyTenantCommand request, CancellationToken cancellationToken)
    {
        var tenant = await _repository.GetByIdAsync(request.TenantId);
        if (tenant == null)
            throw new KeyNotFoundException($"Tenant with ID {request.TenantId} not found.");

        tenant.Name = request.Dto.Name;
        tenant.Address = request.Dto.Address;
        tenant.Phone = request.Dto.Phone;
        tenant.Email = request.Dto.Email;
        tenant.Website = request.Dto.Website;
        tenant.TaxId = request.Dto.TaxId;

        if (request.Dto.LowStockThreshold.HasValue)
        {
            tenant.LowStockThreshold = request.Dto.LowStockThreshold.Value;
        }

        if (request.Dto.EnableBottleManagement.HasValue)
        {
            tenant.EnableBottleManagement = request.Dto.EnableBottleManagement.Value;
        }

        if (request.Dto.PosPaymentVerificationEnabled.HasValue)
        {
            tenant.PosPaymentVerificationEnabled = request.Dto.PosPaymentVerificationEnabled.Value;
        }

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
                Title = "Shop Settings Updated",
                Message = $"Business settings for '{tenant.Name}' were updated.",
                Type = "info",
                Icon = "settings",
                RelatedEntityId = tenant.Id,
                RelatedEntityType = "System",
                Link = "/settings"
            },
            cancellationToken: cancellationToken);

        return new TenantDto
        {
            Id = tenant.Id,
            Name = tenant.Name,
            Code = tenant.Code,
            Address = tenant.Address,
            Phone = tenant.Phone,
            Email = tenant.Email,
            Website = tenant.Website,
            TaxId = tenant.TaxId,
            LowStockThreshold = tenant.LowStockThreshold,
            EnableBottleManagement = tenant.EnableBottleManagement,
            PosPaymentVerificationEnabled = tenant.PosPaymentVerificationEnabled,
            IsActive = tenant.IsActive,
            Status = tenant.Status,
            CreatedAt = tenant.CreatedAt
        };
    }
}
