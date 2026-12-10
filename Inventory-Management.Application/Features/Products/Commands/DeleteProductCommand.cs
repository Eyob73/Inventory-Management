using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;

namespace Inventory_Management.Application.Features.Products.Commands;

public record DeleteProductCommand(Guid Id) : IRequest;

public class DeleteProductCommandHandler : IRequestHandler<DeleteProductCommand>
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ICurrentTenant? _currentTenant;

    public DeleteProductCommandHandler(
        IGenericRepository<Product> productRepository,
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        ICurrentTenant? currentTenant = null)
    {
        _productRepository = productRepository;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
    }

    public async Task Handle(DeleteProductCommand command, CancellationToken cancellationToken)
    {
        var product = await _productRepository.GetByIdAsync(command.Id)
            ?? throw new KeyNotFoundException($"Product with ID {command.Id} not found.");

        await _productRepository.SoftDeleteAsync(product.Id);
        await _unitOfWork.SaveChangesAsync();

        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            _currentTenant?.TenantId ?? product.TenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "Inventory Updated",
                Message = $"Product '{product.Name}' (SKU: {product.SKU}) was removed from catalog.",
                Type = "warning",
                Icon = "inventory_2",
                RelatedEntityId = product.Id,
                RelatedEntityType = "Product",
                Link = "/products"
            },
            cancellationToken: cancellationToken);
    }
}
