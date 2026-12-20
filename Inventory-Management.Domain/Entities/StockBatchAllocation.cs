using Inventory_Management.Domain.Common;
using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Domain.Entities;

public class StockBatchAllocation : IMultiTenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }

    public Guid StockBatchId { get; set; }
    public StockBatch? StockBatch { get; set; }

    public Guid? InventoryTransactionId { get; set; }
    public InventoryTransaction? InventoryTransaction { get; set; }

    public Guid? SaleItemId { get; set; }
    public SaleItem? SaleItem { get; set; }

    public StockBatchAllocationType AllocationType { get; set; }
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public int ReversedQuantity { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

