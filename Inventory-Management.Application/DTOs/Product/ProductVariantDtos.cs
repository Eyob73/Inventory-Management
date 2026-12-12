using Microsoft.AspNetCore.Http;

namespace Inventory_Management.Application.DTOs.Product;

public class VariantAttributeValueSelectionDto
{
    public Guid AttributeId { get; set; }
    public Guid ValueId { get; set; }
    public string AttributeName { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
}

public class VariantAttributeOptionDto
{
    public Guid ValueId { get; set; }
    public string Value { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
}

public class ProductVariantAttributeGroupDto
{
    public Guid AttributeId { get; set; }
    public string AttributeName { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public List<VariantAttributeOptionDto> Values { get; set; } = [];
}

public class VariantAttributeDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public List<VariantAttributeOptionDto> Values { get; set; } = [];
}

public class ProductVariantDto
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public string CombinationKey { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public decimal Cost { get; set; }
    public decimal PurchasePrice { get; set; }
    public int StockQuantity { get; set; }
    public int MinimumStockLevel { get; set; }
    public int? MaximumStockLevel { get; set; }
    public int ReorderLevel { get; set; }
    public string? ImageUrl { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsLowStock { get; set; }
    public bool HasTransactionHistory { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public List<VariantAttributeValueSelectionDto> Attributes { get; set; } = [];
}

public class VariantAttributeInputDto
{
    public string AttributeName { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public int? AttributeDisplayOrder { get; set; }
    public int? ValueDisplayOrder { get; set; }
}

public class UpsertProductVariantItemDto
{
    public Guid? Id { get; set; }
    public string? Name { get; set; }
    public string SKU { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public decimal Price { get; set; }
    public decimal Cost { get; set; }
    public decimal? PurchasePrice { get; set; }
    public int StockQuantity { get; set; }
    public int MinimumStockLevel { get; set; }
    public int? MaximumStockLevel { get; set; }
    public int ReorderLevel { get; set; }
    public string? ImageUrl { get; set; }
    public bool RemoveImage { get; set; }
    public string? ImageFieldKey { get; set; }
    public bool IsActive { get; set; } = true;
    public List<VariantAttributeInputDto> Attributes { get; set; } = [];
}

public class CreateProductVariantDto
{
    public Guid ProductId { get; set; }
    public string? Name { get; set; }
    public string SKU { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public decimal Price { get; set; }
    public decimal Cost { get; set; }
    public decimal? PurchasePrice { get; set; }
    public int StockQuantity { get; set; }
    public int MinimumStockLevel { get; set; }
    public int? MaximumStockLevel { get; set; }
    public int ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public IFormFile? Image { get; set; }
    public string? ImageUrl { get; set; }
    public string? AttributesJson { get; set; }
    public List<VariantAttributeInputDto> Attributes { get; set; } = [];
}

public class UpdateProductVariantDto
{
    public Guid Id { get; set; }
    public string? Name { get; set; }
    public string SKU { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public decimal Price { get; set; }
    public decimal Cost { get; set; }
    public decimal? PurchasePrice { get; set; }
    public int MinimumStockLevel { get; set; }
    public int? MaximumStockLevel { get; set; }
    public int ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public IFormFile? Image { get; set; }
    public bool RemoveImage { get; set; }
    public string? ImageUrl { get; set; }
    public string? AttributesJson { get; set; }
    public List<VariantAttributeInputDto> Attributes { get; set; } = [];
}

public class SetVariantStatusDto
{
    public bool IsActive { get; set; }
}

public class DeleteVariantResultDto
{
    public Guid VariantId { get; set; }
    public Guid ProductId { get; set; }
    public string VariantName { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public bool SoftDeleted { get; set; }
    public bool PermanentlyDeleted { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class ProductVariantSearchFilterDto
{
    public Guid? ProductId { get; set; }
    public string? Search { get; set; }
    public bool? IsActive { get; set; }
    public bool? LowStockOnly { get; set; }
    public bool? OutOfStockOnly { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

