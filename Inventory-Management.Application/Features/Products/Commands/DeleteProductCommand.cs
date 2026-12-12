using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.Products.Commands;

public record DeleteProductCommand(Guid Id) : IRequest;

public class DeleteProductCommandHandler : IRequestHandler<DeleteProductCommand>
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;
    private readonly IGenericRepository<ProductVariantAttributeValue>? _variantAttributeValueRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly ICurrentTenant? _currentTenant;

    public DeleteProductCommandHandler(
        IGenericRepository<Product> productRepository,
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        ICurrentTenant? currentTenant = null,
        IGenericRepository<ProductVariant>? variantRepository = null,
        IGenericRepository<ProductVariantAttributeValue>? variantAttributeValueRepository = null)
    {
        _productRepository = productRepository;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
        _variantRepository = variantRepository;
        _variantAttributeValueRepository = variantAttributeValueRepository;
    }

    public async Task Handle(DeleteProductCommand command, CancellationToken cancellationToken)
    {
        var product = await _productRepository.GetByIdAsync(command.Id)
            ?? throw new KeyNotFoundException($"Product with ID {command.Id} not found.");

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            if (_variantRepository != null)
            {
                var variants = await _variantRepository.Query()
                    .Where(v => v.ProductId == product.Id)
                    .ToListAsync(cancellationToken);

                foreach (var variant in variants)
                {
                    if (_variantAttributeValueRepository != null)
                    {
                        var links = await _variantAttributeValueRepository.Query()
                            .Where(l => l.ProductVariantId == variant.Id)
                            .ToListAsync(cancellationToken);
                        foreach (var link in links)
                        {
                            await _variantAttributeValueRepository.SoftDeleteAsync(link.Id);
                        }
                    }

                    await _variantRepository.SoftDeleteAsync(variant.Id);
                }
            }

            await _productRepository.SoftDeleteAsync(product.Id);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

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
