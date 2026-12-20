namespace Inventory_Management.Domain.Enums;

public enum StockBatchSourceType
{
    OpeningStock = 0,
    Purchase = 1,
    Adjustment = 2,
    SaleReturn = 3,
    LegacyBackfill = 4
}

