namespace Inventory_Management.Application.DTOs.Inventory;

public class InventoryTransactionDto
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public Guid? ProductVariantId { get; set; }
    public string? VariantName { get; set; }
    public string SKU { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public int PreviousQuantity { get; set; }
    public int NewQuantity { get; set; }
    public decimal? UnitCost { get; set; }
    public decimal? TotalCost { get; set; }
    public Guid? StockBatchId { get; set; }
    public string? BatchNumber { get; set; }
    public Guid? ReferenceId { get; set; }
    public string? ReferenceType { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
}

public class InventoryTransactionFilterDto
{
    public Guid? ProductId { get; set; }
    public Guid? ProductVariantId { get; set; }
    public string? Type { get; set; }
    public string? DateRange { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string? SearchTerm { get; set; }
    public int PageIndex { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public class CreateStockAdjustmentDto
{
    public Guid ProductId { get; set; }
    public Guid? ProductVariantId { get; set; }
    public int Quantity { get; set; }
    public decimal? UnitCost { get; set; }
    public Guid? StockBatchId { get; set; }
    public string? BatchNumber { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
}

public class StockBatchDto
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public Guid? ProductVariantId { get; set; }
    public string? VariantName { get; set; }
    public string SKU { get; set; } = string.Empty;
    public Guid? PurchaseItemId { get; set; }
    public Guid? PurchaseId { get; set; }
    public string? PurchaseNumber { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public Guid? SourceReferenceId { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public int InitialQuantity { get; set; }
    public int RemainingQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public decimal RemainingValue { get; set; }
    public DateTime ReceivedAt { get; set; }
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class StockBatchFilterDto
{
    public Guid? ProductId { get; set; }
    public Guid? ProductVariantId { get; set; }
    public bool IncludeDepleted { get; set; } = false;
    public string? SearchTerm { get; set; }
    public int PageIndex { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public class ProductStockBatchesSummaryDto
{
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public Guid? ProductVariantId { get; set; }
    public string? VariantName { get; set; }
    public string SKU { get; set; } = string.Empty;
    public decimal DefaultCost { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalValue { get; set; }
    public decimal AverageUnitCost { get; set; }
    public IReadOnlyList<StockBatchDto> Batches { get; set; } = [];
}

public class VariantStockItemDto
{
    public Guid VariantId { get; set; }
    public string VariantName { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public int StockQuantity { get; set; }
    public int MinimumStockLevel { get; set; }
    public int? MaximumStockLevel { get; set; }
    public int ReorderLevel { get; set; }
    public bool IsActive { get; set; }
    public bool IsLowStock { get; set; }
    public decimal DefaultCost { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal AverageUnitCost { get; set; }
    public decimal InventoryValue { get; set; }
}

public class ProductStockDto
{
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public bool HasVariants { get; set; }
    public int QuantityInStock { get; set; }
    public int MinimumStock { get; set; }
    public decimal DefaultCost { get; set; }
    public decimal AverageUnitCost { get; set; }
    public decimal InventoryValue { get; set; }
    public bool IsReturnable { get; set; }
    public Guid? BottleTypeId { get; set; }
    public string? BottleTypeName { get; set; }
    public int? FullBottles { get; set; }
    public int? EmptyBottles { get; set; }
    public IReadOnlyList<VariantStockItemDto> Variants { get; set; } = [];
    public IReadOnlyList<StockBatchDto> OpenBatches { get; set; } = [];
    public IReadOnlyList<InventoryTransactionDto> RecentTransactions { get; set; } = [];
}
