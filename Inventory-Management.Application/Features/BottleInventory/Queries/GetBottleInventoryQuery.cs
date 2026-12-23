using Inventory_Management.Domain.Entities;
using Inventory_Management.Application.Features.BottleInventory.DTOs;
using Inventory_Management.Application.Interfaces.Repositories;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleInventory.Queries;

public class GetBottleInventoryQuery : IRequest<List<BottleInventoryDto>>
{
}

public class GetBottleInventoryQueryHandler : IRequestHandler<GetBottleInventoryQuery, List<BottleInventoryDto>>
{
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _repository;
    private readonly IGenericRepository<Product>? _productRepository;

    public GetBottleInventoryQueryHandler(
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> repository,
        IGenericRepository<Product>? productRepository = null)
    {
        _repository = repository;
        _productRepository = productRepository;
    }

    public async Task<List<BottleInventoryDto>> Handle(GetBottleInventoryQuery request, CancellationToken cancellationToken)
    {
        var inventory = await _repository.Query()
            .Include(x => x.BottleType)
            .AsNoTracking()
            .Where(x => x.BottleType != null && !x.BottleType.IsDeleted)
            .OrderBy(x => x.BottleType!.Name)
            .ToListAsync(cancellationToken);

        return await BottleInventoryProjection.MapAsync(inventory, _productRepository, cancellationToken);
    }
}

internal static class BottleInventoryProjection
{
    public static async Task<List<BottleInventoryDto>> MapAsync(
        List<Inventory_Management.Domain.Entities.BottleInventory> inventory,
        IGenericRepository<Product>? productRepository,
        CancellationToken cancellationToken)
    {
        var productsByBottleType = new Dictionary<Guid, List<BottleLinkedProductDto>>();

        if (productRepository != null && inventory.Count > 0)
        {
            var btIds = inventory.Select(x => x.BottleTypeId).Distinct().ToList();
            var linkedProducts = await productRepository.Query()
                .AsNoTracking()
                .Where(p => !p.IsDeleted && p.IsReturnable && p.BottleTypeId.HasValue && btIds.Contains(p.BottleTypeId.Value))
                .OrderBy(p => p.Name)
                .Select(p => new
                {
                    BottleTypeId = p.BottleTypeId!.Value,
                    p.Id,
                    p.Name,
                    p.SKU,
                    p.QuantityInStock
                })
                .ToListAsync(cancellationToken);

            foreach (var group in linkedProducts.GroupBy(p => p.BottleTypeId))
            {
                productsByBottleType[group.Key] = group
                    .Select(p => new BottleLinkedProductDto
                    {
                        ProductId = p.Id,
                        Name = p.Name,
                        SKU = p.SKU,
                        QuantityInStock = Math.Max(0, p.QuantityInStock)
                    })
                    .ToList();
            }
        }

        return inventory.Select(x =>
        {
            var linked = productsByBottleType.TryGetValue(x.BottleTypeId, out var list)
                ? list
                : new List<BottleLinkedProductDto>();
            var required = linked.Sum(p => p.QuantityInStock);
            var removable = Math.Max(0, x.FullBottles - required);

            return new BottleInventoryDto
            {
                Id = x.Id,
                TenantId = x.TenantId,
                BottleTypeId = x.BottleTypeId,
                BottleTypeName = x.BottleType?.Name ?? string.Empty,
                FullBottles = x.FullBottles,
                EmptyBottles = x.EmptyBottles,
                TotalBottles = x.FullBottles + x.EmptyBottles,
                RequiredFullBottles = required,
                RemovableFullBottles = removable,
                LinkedProductsCount = linked.Count,
                LinkedProducts = linked,
                DamagedBottles = x.DamagedBottles,
                LostBottles = x.LostBottles,
                WithCustomers = x.WithCustomers,
                LastUpdatedAt = x.LastUpdatedAt
            };
        }).ToList();
    }
}

