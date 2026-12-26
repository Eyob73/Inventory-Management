using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.Products.Queries;

public record GetProductByBarcodeQuery(string Barcode, bool IncludeCost = true) : IRequest<ProductDto>;

public class GetProductByBarcodeQueryHandler : IRequestHandler<GetProductByBarcodeQuery, ProductDto>
{
    private readonly IGenericRepository<Product> _repository;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;
    private readonly IGenericRepository<Tenant>? _tenantRepository;
    private readonly ICurrentTenant? _currentTenant;

    public GetProductByBarcodeQueryHandler(
        IGenericRepository<Product> repository,
        IGenericRepository<ProductVariant>? variantRepository = null,
        IGenericRepository<Tenant>? tenantRepository = null,
        ICurrentTenant? currentTenant = null)
    {
        _repository = repository;
        _variantRepository = variantRepository;
        _tenantRepository = tenantRepository;
        _currentTenant = currentTenant;
    }

    public async Task<ProductDto> Handle(GetProductByBarcodeQuery request, CancellationToken cancellationToken)
    {
        var barcode = request.Barcode.Trim();
        var tenantThreshold = 10;
        if (_tenantRepository != null && _currentTenant?.TenantId != null)
        {
            tenantThreshold = await _tenantRepository.Query()
                .AsNoTracking()
                .Where(t => t.Id == _currentTenant.TenantId.Value)
                .Select(t => (int?)t.LowStockThreshold)
                .FirstOrDefaultAsync(cancellationToken) ?? 10;
        }

        Guid? matchedVariantId = null;
        var product = await _repository.Query()
            .AsNoTracking()
            .Include(p => p.BottleType)
            .Include(p => p.Variants.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                    .ThenInclude(l => l.VariantAttributeValue!)
                        .ThenInclude(val => val.VariantAttribute)
            .FirstOrDefaultAsync(p => p.Barcode == barcode, cancellationToken);

        if (product == null && _variantRepository != null)
        {
            var variant = await _variantRepository.Query()
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.Barcode == barcode, cancellationToken);

            if (variant != null)
            {
                matchedVariantId = variant.Id;
                product = await _repository.Query()
                    .AsNoTracking()
                    .Include(p => p.BottleType)
                    .Include(p => p.Variants.Where(v => !v.IsDeleted))
                        .ThenInclude(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                            .ThenInclude(l => l.VariantAttributeValue!)
                                .ThenInclude(val => val.VariantAttribute)
                    .FirstOrDefaultAsync(p => p.Id == variant.ProductId, cancellationToken);
            }
        }

        if (product == null)
            throw new KeyNotFoundException($"Product with barcode {barcode} not found.");

        return ProductDtoMapper.MapProduct(product, request.IncludeCost, tenantThreshold, matchedVariantId: matchedVariantId);
    }
}
