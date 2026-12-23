using Inventory_Management.Domain.Entities;
using Inventory_Management.Application.Features.BottleInventory.DTOs;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.DTOs.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleInventory.Queries;

public class GetPagedBottleInventoryQuery : IRequest<PagedResponse<BottleInventoryDto>>
{
    public PagedRequest Request { get; set; }

    public GetPagedBottleInventoryQuery(PagedRequest request)
    {
        Request = request;
    }
}

public class GetPagedBottleInventoryQueryHandler : IRequestHandler<GetPagedBottleInventoryQuery, PagedResponse<BottleInventoryDto>>
{
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _repository;
    private readonly IGenericRepository<Product>? _productRepository;

    public GetPagedBottleInventoryQueryHandler(
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> repository,
        IGenericRepository<Product>? productRepository = null)
    {
        _repository = repository;
        _productRepository = productRepository;
    }

    public async Task<PagedResponse<BottleInventoryDto>> Handle(GetPagedBottleInventoryQuery request, CancellationToken cancellationToken)
    {
        var query = _repository.Query()
            .Include(x => x.BottleType)
            .AsNoTracking()
            .Where(x => x.BottleType != null && !x.BottleType.IsDeleted);

        if (!string.IsNullOrWhiteSpace(request.Request.Search))
        {
            var search = request.Request.Search.ToLower();
            query = query.Where(x => x.BottleType != null && x.BottleType.Name.ToLower().Contains(search));
        }

        var page = Math.Max(1, request.Request.Page);
        var pageSize = Math.Clamp(request.Request.PageSize <= 0 ? 10 : request.Request.PageSize, 1, 200);
        var totalCount = await query.CountAsync(cancellationToken);

        query = request.Request.Descending
            ? query.OrderByDescending(x => x.BottleType!.Name)
            : query.OrderBy(x => x.BottleType!.Name);

        var inventoryPage = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = await BottleInventoryProjection.MapAsync(inventoryPage, _productRepository, cancellationToken);

        return new PagedResponse<BottleInventoryDto>
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }
}
