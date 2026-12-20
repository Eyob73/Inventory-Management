using Inventory_Management.Domain.Common;

namespace Inventory_Management.Domain.Entities;

public class SaleItem : IMultiTenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public Guid SaleId { get; set; }
    public Sale? Sale { get; set; }

    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? ProductVariantId { get; set; }
    public ProductVariant? ProductVariant { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? VariantName { get; set; }
    public string? VariantAttributesJson { get; set; }
    public string SKU { get; set; } = string.Empty;

    public int Quantity { get; set; }
    public int ReturnedQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal Subtotal { get; set; }
    public decimal TotalPrice { get; set; }

    /// <summary>
    /// Snapshot unit cost at the time of sale (FIFO weighted across consumed stock batches).
    /// Nullable for backward compatibility with legacy pre-migration records.
    /// </summary>
    public decimal? UnitCost { get; set; }

    /// <summary>
    /// Snapshot total COGS at the time of sale (exact sum of batch allocations).
    /// </summary>
    public decimal? TotalCost { get; set; }

    /// <summary>
    /// Cumulative cost restored by partial sales returns.
    /// </summary>
    public decimal ReturnedTotalCost { get; set; }

    public Guid? BottleTypeId { get; set; }
    public bool IsBottleExchange { get; set; }
    public decimal BottleDepositAmount { get; set; }

    public ICollection<StockBatchAllocation> BatchAllocations { get; set; } = new List<StockBatchAllocation>();
}
