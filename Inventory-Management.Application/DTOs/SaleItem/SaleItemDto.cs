using Inventory_Management.Application.DTOs.Product;

namespace Inventory_Management.Application.DTOs.SaleItem;

public class SaleItemDto
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid SaleId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public Guid? ProductVariantId { get; set; }
    public string? VariantName { get; set; }
    public string SKU { get; set; } = string.Empty;
    public List<VariantAttributeValueSelectionDto> VariantAttributes { get; set; } = [];
    public int Quantity { get; set; }
    public int ReturnedQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal Subtotal { get; set; }
    public decimal TotalPrice { get; set; }
    public decimal? UnitCost { get; set; }
    public decimal? TotalCost { get; set; }
    public decimal? ReturnedTotalCost { get; set; }
    public bool IsBottleExchange { get; set; }
    public decimal BottleDepositAmount { get; set; }
}

