using Inventory_Management.Domain.Entities;
using Inventory_Management.Application.Features.BottleTransactions.DTOs;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleTransactions.Queries;

public class GetBottleTransactionsQuery : IRequest<List<BottleTransactionDto>>
{
}

public class GetBottleTransactionsQueryHandler : IRequestHandler<GetBottleTransactionsQuery, List<BottleTransactionDto>>
{
    private readonly IGenericRepository<BottleTransaction> _repository;
    private readonly IGenericRepository<Product>? _productRepository;
    private readonly ICurrentTenant? _currentTenant;

    public GetBottleTransactionsQueryHandler(
        IGenericRepository<BottleTransaction> repository,
        IGenericRepository<Product>? productRepository = null,
        ICurrentTenant? currentTenant = null)
    {
        _repository = repository;
        _productRepository = productRepository;
        _currentTenant = currentTenant;
    }

    public async Task<List<BottleTransactionDto>> Handle(GetBottleTransactionsQuery request, CancellationToken cancellationToken)
    {
        var items = await _repository.Query()
            .Include(x => x.BottleType)
            .Include(x => x.Customer)
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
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
                CreatedAt = x.CreatedAt,
                CreatedBy = x.CreatedBy
            })
            .ToListAsync(cancellationToken);

        await BottleTransactionProductResolver.PopulateAsync(items, _productRepository, _currentTenant?.TenantId, cancellationToken);
        return items;
    }
}

internal static class BottleTransactionProductResolver
{
    private static readonly HashSet<string> ProductReferenceTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "FullBottleAdd",
        "FullBottleDecrease",
        "OpeningStock",
        "Product"
    };

    public static async Task PopulateAsync(
        List<BottleTransactionDto> items,
        IGenericRepository<Product>? productRepository,
        Guid? currentTenantId,
        CancellationToken cancellationToken)
    {
        if (productRepository == null || items.Count == 0)
            return;

        var productIds = items
            .Where(x => x.ReferenceId.HasValue
                        && !string.IsNullOrWhiteSpace(x.ReferenceType)
                        && ProductReferenceTypes.Contains(x.ReferenceType))
            .Select(x => x.ReferenceId!.Value)
            .Distinct()
            .ToList();

        if (productIds.Count == 0)
            return;

        var productsQuery = productRepository.Query()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => productIds.Contains(p.Id));

        if (currentTenantId.HasValue)
        {
            productsQuery = productsQuery.Where(p => p.TenantId == currentTenantId.Value);
        }

        var productMap = await productsQuery
            .Select(p => new { p.Id, p.TenantId, p.Name })
            .ToDictionaryAsync(p => p.Id, p => (p.TenantId, p.Name), cancellationToken);

        foreach (var item in items)
        {
            if (item.ReferenceId.HasValue
                && !string.IsNullOrWhiteSpace(item.ReferenceType)
                && ProductReferenceTypes.Contains(item.ReferenceType)
                && productMap.TryGetValue(item.ReferenceId.Value, out var product)
                && (currentTenantId.HasValue || product.TenantId == item.TenantId))
            {
                item.ProductId = item.ReferenceId.Value;
                item.ProductName = product.Name;
            }
        }
    }
}
