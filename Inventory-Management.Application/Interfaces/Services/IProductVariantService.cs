using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Domain.Entities;

namespace Inventory_Management.Application.Interfaces.Services;

public interface IProductVariantService
{
    Task<IReadOnlyList<VariantAttributeDto>> GetTenantAttributesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductVariantDto>> GetByProductIdAsync(Guid productId, bool includeCost = true, CancellationToken cancellationToken = default);
    Task<ProductVariantDto> GetByIdAsync(Guid variantId, bool includeCost = true, CancellationToken cancellationToken = default);
    Task<PagedResponse<ProductVariantDto>> SearchAsync(ProductVariantSearchFilterDto filter, bool includeCost = true, CancellationToken cancellationToken = default);
    Task<ProductVariantDto> CreateVariantAsync(CreateProductVariantDto dto, CancellationToken cancellationToken = default);
    Task<ProductVariantDto> UpdateVariantAsync(UpdateProductVariantDto dto, CancellationToken cancellationToken = default);
    Task<ProductVariantDto> SetActiveStatusAsync(Guid variantId, bool isActive, CancellationToken cancellationToken = default);
    Task<DeleteVariantResultDto> DeleteVariantAsync(Guid variantId, string? performedBy = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Synchronizes all variants and attribute values for a product inside an active transaction,
    /// preserving existing variant IDs and transaction history, safely archiving (soft-deleting) removed variants
    /// with transaction history while permanently deleting unreferenced variants,
    /// validating SKU/Barcode/Combination uniqueness, recording opening stock movements, and keeping
    /// Product.QuantityInStock synchronized with total non-deleted variant stock.
    /// </summary>
    Task SyncProductVariantsAsync(
        Product product,
        IReadOnlyList<UpsertProductVariantItemDto> requestedVariants,
        IReadOnlyDictionary<string, Microsoft.AspNetCore.Http.IFormFile>? variantImages = null,
        bool isNewProduct = false,
        string? createdBy = null,
        CancellationToken cancellationToken = default);
}

