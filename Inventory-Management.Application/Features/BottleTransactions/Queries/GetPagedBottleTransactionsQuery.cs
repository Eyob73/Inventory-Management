using Inventory_Management.Domain.Entities;
using Inventory_Management.Application.Features.BottleTransactions.DTOs;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.DTOs.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleTransactions.Queries;

public class GetPagedBottleTransactionsQuery : IRequest<PagedResponse<BottleTransactionDto>>
{
    public PagedRequest Request { get; set; }

    public GetPagedBottleTransactionsQuery(PagedRequest request)
    {
        Request = request;
    }
}

public class GetPagedBottleTransactionsQueryHandler : IRequestHandler<GetPagedBottleTransactionsQuery, PagedResponse<BottleTransactionDto>>
{
    private readonly IGenericRepository<BottleTransaction> _repository;
    private readonly IGenericRepository<Product>? _productRepository;
    private readonly ICurrentTenant? _currentTenant;

    public GetPagedBottleTransactionsQueryHandler(
        IGenericRepository<BottleTransaction> repository,
        IGenericRepository<Product>? productRepository = null,
        ICurrentTenant? currentTenant = null)
    {
        _repository = repository;
        _productRepository = productRepository;
        _currentTenant = currentTenant;
    }

    public async Task<PagedResponse<BottleTransactionDto>> Handle(GetPagedBottleTransactionsQuery request, CancellationToken cancellationToken)
    {
        var query = _repository.Query()
            .Include(x => x.BottleType)
            .Include(x => x.Customer)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.Request.Search))
        {
            var search = request.Request.Search.ToLower();
            query = query.Where(x => (x.BottleType != null && x.BottleType.Name.ToLower().Contains(search)) ||
                                     (x.Customer != null && x.Customer.Name.ToLower().Contains(search)) ||
                                     (x.Notes != null && x.Notes.ToLower().Contains(search)));
        }

        if (request.Request.Status.HasValue)
        {
            query = query.Where(x => (int)x.TransactionType == request.Request.Status.Value);
        }

        var page = Math.Max(1, request.Request.Page);
        var pageSize = Math.Clamp(request.Request.PageSize <= 0 ? 20 : request.Request.PageSize, 1, 200);

        var totalCount = await query.CountAsync(cancellationToken);

        query = request.Request.Descending
            ? query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            : query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id);

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new BottleTransactionDto
            {
                Id = x.Id,
                TenantId = x.TenantId,
                BottleTypeId = x.BottleTypeId,
                BottleTypeName = x.BottleType != null ? x.BottleType.Name : string.Empty,
                CustomerId = x.CustomerId,
                CustomerName = x.Customer != null ? x.Customer.Name : null,
                TransactionType = x.TransactionType.ToString(),
                Quantity = x.Quantity,
                PreviousFullBottles = x.PreviousFullBottles,
                NewFullBottles = x.NewFullBottles,
                PreviousEmptyBottles = x.PreviousEmptyBottles,
                NewEmptyBottles = x.NewEmptyBottles,
                DepositAmount = x.DepositAmount,
                ReferenceType = x.ReferenceType,
                ReferenceId = x.ReferenceId,
                Notes = x.Notes,
                CreatedBy = x.CreatedBy,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync(cancellationToken);

        await BottleTransactionProductResolver.PopulateAsync(items, _productRepository, _currentTenant?.TenantId, cancellationToken);

        return new PagedResponse<BottleTransactionDto>
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }
}
