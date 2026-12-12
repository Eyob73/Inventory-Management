using Microsoft.AspNetCore.Http;

namespace Inventory_Management.Application.DTOs.Product;

public class UpdateProductDto
{
    public Guid Id { get; set; }
    public string? Name { get; set; }
    public string? SKU { get; set; }
    public string? Barcode { get; set; }
    public string? Description { get; set; }
    public IFormFile? Image { get; set; }
    public bool RemoveImage { get; set; }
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
    public bool IsReturnable { get; set; }
    public Guid? BottleTypeId { get; set; }
    public string? VariantsJson { get; set; }
    public List<IFormFile>? VariantImages { get; set; }
    public List<string>? VariantImageKeys { get; set; }
}

