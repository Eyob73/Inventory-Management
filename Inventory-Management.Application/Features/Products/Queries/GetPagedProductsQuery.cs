using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Services;
using Inventory_Management.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.Products.Queries;

public record GetPagedProductsQuery(PagedRequest Request, bool IncludeCost = true) : IRequest<PagedResponse<ProductDto>>;

public class GetPagedProductsQueryHandler : IRequestHandler<GetPagedProductsQuery, PagedResponse<ProductDto>>
{
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<PurchaseItem>? _purchaseItemRepository;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;
    private readonly IGenericRepository<Tenant>? _tenantRepository;
    private readonly ICurrentTenant? _currentTenant;
    private readonly IGenericRepository<StockBatch>? _stockBatchRepository;

    public GetPagedProductsQueryHandler(
        IGenericRepository<Product> productRepository,
        IGenericRepository<PurchaseItem>? purchaseItemRepository = null,
        IGenericRepository<ProductVariant>? variantRepository = null,
        IGenericRepository<Tenant>? tenantRepository = null,
        ICurrentTenant? currentTenant = null,
        IGenericRepository<StockBatch>? stockBatchRepository = null)
    {
        _productRepository = productRepository;
        _purchaseItemRepository = purchaseItemRepository;
        _variantRepository = variantRepository;
        _tenantRepository = tenantRepository;
        _currentTenant = currentTenant;
        _stockBatchRepository = stockBatchRepository;
    }

    public async Task<PagedResponse<ProductDto>> Handle(GetPagedProductsQuery query, CancellationToken cancellationToken)
    {
        var request = query.Request;
        var tenantThreshold = 10;
        if (_tenantRepository != null && _currentTenant?.TenantId != null)
        {
            tenantThreshold = await _tenantRepository.Query()
                .AsNoTracking()
                .Where(t => t.Id == _currentTenant.TenantId.Value)
                .Select(t => (int?)t.LowStockThreshold)
                .FirstOrDefaultAsync(cancellationToken) ?? 10;
        }

        var search = request.Search?.Trim().ToLower();
        var hasSearch = !string.IsNullOrWhiteSpace(search);
        var hasCategory = request.CategoryId.HasValue && request.CategoryId.Value != Guid.Empty;
        var catId = request.CategoryId ?? Guid.Empty;
        var filterLowStock = request.Status == 1;
        var filterOutOfStock = request.Status == 2;

        IQueryable<Product> baseQuery = _productRepository.Query()
            .AsNoTracking()
            .Include(p => p.BottleType)
            .Include(p => p.Variants.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                    .ThenInclude(l => l.VariantAttributeValue!)
                        .ThenInclude(val => val.VariantAttribute);

        baseQuery = baseQuery.Where(p =>
            (!hasSearch
                || p.Name.ToLower().Contains(search!)
                || p.SKU.ToLower().Contains(search!)
                || (p.Barcode != null && p.Barcode.ToLower().Contains(search!))
                || (p.Description != null && p.Description.ToLower().Contains(search!))
                || p.Variants.Any(v => !v.IsDeleted && (
                    v.Name.ToLower().Contains(search!)
                    || v.SKU.ToLower().Contains(search!)
                    || (v.Barcode != null && v.Barcode.ToLower().Contains(search!)))))
            && (!hasCategory || p.CategoryId == catId)
            && (!filterLowStock || (!p.HasVariants
                ? p.QuantityInStock > 0 && p.QuantityInStock <= 15
                : p.Variants.Any(v => !v.IsDeleted && v.StockQuantity > 0 && v.StockQuantity <= (v.ReorderLevel > 0 || v.MinimumStockLevel > 0 ? Math.Max(v.MinimumStockLevel, v.ReorderLevel) : tenantThreshold))))
            && (!filterOutOfStock || (!p.HasVariants
                ? p.QuantityInStock <= 0
                : p.Variants.Where(v => !v.IsDeleted).Sum(v => v.StockQuantity) <= 0
                    || p.Variants.Any(v => !v.IsDeleted && v.IsActive && v.StockQuantity <= 0))));

        baseQuery = request.OrderBy switch
        {
            "sku" => request.Descending ? baseQuery.OrderByDescending(p => p.SKU) : baseQuery.OrderBy(p => p.SKU),
            "price" => request.Descending ? baseQuery.OrderByDescending(p => p.Price) : baseQuery.OrderBy(p => p.Price),
            "quantityInStock" => request.Descending ? baseQuery.OrderByDescending(p => p.QuantityInStock) : baseQuery.OrderBy(p => p.QuantityInStock),
            "createdAt" => request.Descending ? baseQuery.OrderByDescending(p => p.CreatedAt) : baseQuery.OrderBy(p => p.CreatedAt),
            _ => request.Descending ? baseQuery.OrderByDescending(p => p.Name) : baseQuery.OrderBy(p => p.Name)
        };

        var totalCount = await baseQuery.CountAsync(cancellationToken);
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 20 : request.PageSize;

        var items = await baseQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var mappedItems = items
            .Select(p => ProductDtoMapper.MapProduct(p, query.IncludeCost, tenantThreshold))
            .ToList();

        // Snapshot counts and inventory valuation without double-counting parent products that have variants
        var simpleStockSnapshot = await _productRepository.Query()
            .AsNoTracking()
            .Where(p => !p.HasVariants)
            .Select(p => new { p.Id, p.Cost, p.Price, p.QuantityInStock })
            .ToListAsync(cancellationToken);

        var variantSnapshot = _variantRepository != null
            ? await _variantRepository.Query()
                .AsNoTracking()
                .Where(v => v.Product != null && !v.Product.IsDeleted && v.Product.HasVariants)
                .Select(v => new { v.Id, v.ProductId, v.Cost, v.PurchasePrice, v.Price, v.StockQuantity, v.MinimumStockLevel, v.ReorderLevel })
                .ToListAsync(cancellationToken)
            : [];

        var lowStockCount = simpleStockSnapshot.Count(p => p.QuantityInStock > 0 && p.QuantityInStock <= 15)
            + variantSnapshot.Count(v =>
            {
                var threshold = v.ReorderLevel > 0 || v.MinimumStockLevel > 0
                    ? Math.Max(v.MinimumStockLevel, v.ReorderLevel)
                    : tenantThreshold;
                return v.StockQuantity > 0 && v.StockQuantity <= threshold;
            });

        var outOfStockCount = simpleStockSnapshot.Count(p => p.QuantityInStock <= 0)
            + variantSnapshot.Count(v => v.StockQuantity <= 0);

        decimal totalInventoryValue;
        if (query.IncludeCost)
        {
            var batchLookup = await InventoryValuationHelper.GetStockBatchTotalsAsync(_stockBatchRepository, cancellationToken);
            var purchaseUnitCosts = await InventoryValuationHelper.GetPurchaseUnitCostsAsync(_purchaseItemRepository, cancellationToken);
            var variantPurchaseCosts = await InventoryValuationHelper.GetVariantPurchaseUnitCostsAsync(_purchaseItemRepository, cancellationToken);

            var simpleValue = InventoryValuationHelper.CalculateCostInventoryValue(
                simpleStockSnapshot.Select(p => (p.Id, p.Cost, p.QuantityInStock)),
                purchaseUnitCosts,
                batchLookup);

            var variantsValue = 0m;
            foreach (var v in variantSnapshot)
            {
                var fallbackCost = variantPurchaseCosts.TryGetValue(v.Id, out var vpc)
                    ? vpc
                    : (v.Cost > 0 ? v.Cost : v.PurchasePrice);
                InventoryValuationHelper.BatchTotals? bt = null;
                batchLookup.Variants.TryGetValue(v.Id, out bt);
                var (_, value) = InventoryValuationHelper.ResolveRowValuation(v.StockQuantity, fallbackCost, bt);
                variantsValue += value;
            }

            totalInventoryValue = Math.Round(simpleValue + variantsValue, 2);
        }
        else
        {
            var simpleSelling = InventoryValuationHelper.CalculateSellingInventoryValue(
                simpleStockSnapshot.Select(p => (p.QuantityInStock, p.Price)));
            var variantSelling = InventoryValuationHelper.CalculateSellingInventoryValue(
                variantSnapshot.Select(v => (v.StockQuantity, v.Price)));
            totalInventoryValue = Math.Round(simpleSelling + variantSelling, 2);
        }

        return new PagedResponse<ProductDto>
        {
            Items = mappedItems,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            LowStockCount = lowStockCount,
            OutOfStockCount = outOfStockCount,
            TotalInventoryValue = totalInventoryValue
        };
    }
}
