namespace Inventory_Management.Application.DTOs.PurchaseItem;

public class UpdatePurchaseItemDto
{
    public Guid Id { get; set; }
    public Guid PurchaseId { get; set; }
    public Guid ProductId { get; set; }
    public Guid? ProductVariantId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; }
}
