using Inventory_Management.Domain.Common;
using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Domain.Entities;

public class StockBatch : IMultiTenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }

    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    public Guid? ProductVariantId { get; set; }
    public ProductVariant? ProductVariant { get; set; }

    public Guid? PurchaseItemId { get; set; }
    public PurchaseItem? PurchaseItem { get; set; }

    public StockBatchSourceType SourceType { get; set; } = StockBatchSourceType.Purchase;
    public Guid? SourceReferenceId { get; set; }
    public string BatchNumber { get; set; } = string.Empty;

    public int InitialQuantity { get; set; }
    public int RemainingQuantity { get; set; }

    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }

    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<StockBatchAllocation> Allocations { get; set; } = new List<StockBatchAllocation>();
}

