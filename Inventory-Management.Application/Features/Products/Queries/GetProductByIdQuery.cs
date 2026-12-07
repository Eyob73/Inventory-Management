using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Domain.Entities;
using MediatR;

namespace Inventory_Management.Application.Features.Products.Queries;

public record GetProductByIdQuery(Guid Id, bool IncludeCost = true) : IRequest<ProductDto>;

public class GetProductByIdQueryHandler : IRequestHandler<GetProductByIdQuery, ProductDto>
{
    private readonly IGenericRepository<Product> _productRepository;

    public GetProductByIdQueryHandler(IGenericRepository<Product> productRepository)
    {
        _productRepository = productRepository;
    }

    public async Task<ProductDto> Handle(GetProductByIdQuery request, CancellationToken cancellationToken)
    {
        var p = await _productRepository.GetByIdAsync(request.Id)
            ?? throw new KeyNotFoundException($"Product with ID {request.Id} not found.");

        return new ProductDto
        {
            Id = p.Id,
            TenantId = p.TenantId,
            Name = p.Name,
            SKU = p.SKU,
            Barcode = p.Barcode,
            Description = p.Description,
            ImageUrl = p.ImageUrl,
            Price = p.Price,
            Cost = request.IncludeCost ? p.Cost : 0m,
            QuantityInStock = p.QuantityInStock,
            MinimumStock = p.MinimumStock,
            IsActive = p.IsActive,
            CategoryId = p.CategoryId,
            SupplierId = p.SupplierId,
            CreatedAt = p.CreatedAt,
            UpdatedAt = p.UpdatedAt,
            IsReturnable = p.IsReturnable,
            BottleTypeId = p.BottleTypeId,
            BottleDepositAmount = p.BottleDepositAmount
        };
    }
}
