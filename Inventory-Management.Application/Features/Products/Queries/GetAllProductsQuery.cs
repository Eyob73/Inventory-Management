using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.Products.Queries;

public record GetAllProductsQuery(bool IncludeCost = true) : IRequest<IEnumerable<ProductDto>>;

public class GetAllProductsQueryHandler : IRequestHandler<GetAllProductsQuery, IEnumerable<ProductDto>>
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<Tenant>? _tenantRepository;
    private readonly ICurrentTenant? _currentTenant;

    public GetAllProductsQueryHandler(
        IGenericRepository<Product> productRepository,
        IGenericRepository<Tenant>? tenantRepository = null,
        ICurrentTenant? currentTenant = null)
    {
        _productRepository = productRepository;
        _tenantRepository = tenantRepository;
        _currentTenant = currentTenant;
    }

    public async Task<IEnumerable<ProductDto>> Handle(GetAllProductsQuery request, CancellationToken cancellationToken)
    {
        var tenantThreshold = 10;
        if (_tenantRepository != null && _currentTenant?.TenantId != null)
        {
            tenantThreshold = await _tenantRepository.Query()
                .AsNoTracking()
                .Where(t => t.Id == _currentTenant.TenantId.Value)
                .Select(t => (int?)t.LowStockThreshold)
                .FirstOrDefaultAsync(cancellationToken) ?? 10;
        }

        var products = await _productRepository.Query()
            .AsNoTracking()
            .Include(p => p.BottleType)
            .Include(p => p.Variants.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                    .ThenInclude(l => l.VariantAttributeValue!)
                        .ThenInclude(val => val.VariantAttribute)
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);

        return products
            .Select(p => ProductDtoMapper.MapProduct(p, request.IncludeCost, tenantThreshold))
            .ToList();
    }
}
