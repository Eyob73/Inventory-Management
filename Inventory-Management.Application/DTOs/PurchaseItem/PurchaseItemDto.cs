using Inventory_Management.Application.DTOs.Product;

namespace Inventory_Management.Application.DTOs.PurchaseItem;

public class PurchaseItemDto
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid PurchaseId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public Guid? ProductVariantId { get; set; }
    public string? VariantName { get; set; }
    public string SKU { get; set; } = string.Empty;
    public List<VariantAttributeValueSelectionDto> VariantAttributes { get; set; } = [];
    public int Quantity { get; set; }
    public int ReturnedQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public Guid? StockBatchId { get; set; }
    public string? BatchNumber { get; set; }
    public int? BatchRemainingQuantity { get; set; }
    public bool IsReturnable { get; set; }
    public Guid? BottleTypeId { get; set; }
    public string? BottleTypeName { get; set; }
}

