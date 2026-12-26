using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.Products.Queries;

public record GetProductByIdQuery(Guid Id, bool IncludeCost = true) : IRequest<ProductDto>;

public class GetProductByIdQueryHandler : IRequestHandler<GetProductByIdQuery, ProductDto>
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<SaleItem>? _saleItemRepository;
    private readonly IGenericRepository<PurchaseItem>? _purchaseItemRepository;
    private readonly IGenericRepository<InventoryTransaction>? _transactionRepository;
    private readonly IGenericRepository<Tenant>? _tenantRepository;
    private readonly ICurrentTenant? _currentTenant;

    public GetProductByIdQueryHandler(
        IGenericRepository<Product> productRepository,
        IGenericRepository<SaleItem>? saleItemRepository = null,
        IGenericRepository<PurchaseItem>? purchaseItemRepository = null,
        IGenericRepository<InventoryTransaction>? transactionRepository = null,
        IGenericRepository<Tenant>? tenantRepository = null,
        ICurrentTenant? currentTenant = null)
    {
        _productRepository = productRepository;
        _saleItemRepository = saleItemRepository;
        _purchaseItemRepository = purchaseItemRepository;
        _transactionRepository = transactionRepository;
        _tenantRepository = tenantRepository;
        _currentTenant = currentTenant;
    }

    public async Task<ProductDto> Handle(GetProductByIdQuery request, CancellationToken cancellationToken)
    {
        var p = await _productRepository.Query()
            .AsNoTracking()
            .Include(x => x.BottleType)
            .Include(x => x.Variants.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                    .ThenInclude(l => l.VariantAttributeValue!)
                        .ThenInclude(val => val.VariantAttribute)
            .FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken)
            ?? throw new KeyNotFoundException($"Product with ID {request.Id} not found.");

        var tenantThreshold = 10;
        if (_tenantRepository != null && _currentTenant?.TenantId != null)
        {
            tenantThreshold = await _tenantRepository.Query()
                .AsNoTracking()
                .Where(t => t.Id == _currentTenant.TenantId.Value)
                .Select(t => (int?)t.LowStockThreshold)
                .FirstOrDefaultAsync(cancellationToken) ?? 10;
        }

        var variantIds = p.Variants.Where(v => !v.IsDeleted).Select(v => v.Id).ToList();
        var variantsWithHistory = new HashSet<Guid>();
        if (variantIds.Count > 0)
        {
            if (_saleItemRepository != null)
            {
                variantsWithHistory.UnionWith(await _saleItemRepository.Query()
                    .Where(s => s.ProductVariantId.HasValue && variantIds.Contains(s.ProductVariantId.Value))
                    .Select(s => s.ProductVariantId!.Value)
                    .Distinct()
                    .ToListAsync(cancellationToken));
            }
            if (_purchaseItemRepository != null)
            {
                variantsWithHistory.UnionWith(await _purchaseItemRepository.Query()
                    .Where(pi => pi.ProductVariantId.HasValue && variantIds.Contains(pi.ProductVariantId.Value))
                    .Select(pi => pi.ProductVariantId!.Value)
                    .Distinct()
                    .ToListAsync(cancellationToken));
            }
            if (_transactionRepository != null)
            {
                variantsWithHistory.UnionWith(await _transactionRepository.Query()
                    .Where(t => t.ProductVariantId.HasValue && variantIds.Contains(t.ProductVariantId.Value))
                    .Select(t => t.ProductVariantId!.Value)
                    .Distinct()
                    .ToListAsync(cancellationToken));
            }
        }

        return ProductDtoMapper.MapProduct(p, request.IncludeCost, tenantThreshold, variantsWithHistory);
    }
}
