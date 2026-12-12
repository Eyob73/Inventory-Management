namespace Inventory_Management.Application.DTOs.Product;

public class ProductDto
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public decimal Price { get; set; }
    public decimal Cost { get; set; }
    public int QuantityInStock { get; set; }
    public int MinimumStock { get; set; }
    public int ReorderLevel { get; set; }
    public int? MaximumStockLevel { get; set; }
    public bool HasVariants { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid CategoryId { get; set; }
    public Guid? SupplierId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public bool IsReturnable { get; set; }
    public Guid? BottleTypeId { get; set; }
    public decimal BottleDepositAmount { get; set; }

    public int VariantCount { get; set; }
    public int ActiveVariantCount { get; set; }
    public int TotalVariantStock { get; set; }
    public decimal? MinVariantPrice { get; set; }
    public decimal? MaxVariantPrice { get; set; }
    public Guid? MatchedVariantId { get; set; }
    public ProductVariantDto? MatchedVariant { get; set; }
    public List<ProductVariantAttributeGroupDto> VariantAttributes { get; set; } = [];
    public List<ProductVariantDto> Variants { get; set; } = [];
}
