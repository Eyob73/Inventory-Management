namespace Inventory_Management.Application.Features.BottleInventory.DTOs;

public class BottleLinkedProductDto
{
    public Guid ProductId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public int QuantityInStock { get; set; }
}

public class BottleInventoryDto
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid BottleTypeId { get; set; }
    public string BottleTypeName { get; set; } = string.Empty;
    public int FullBottles { get; set; }
    public int EmptyBottles { get; set; }
    public int TotalBottles { get; set; }
    public int RequiredFullBottles { get; set; }
    public int RemovableFullBottles { get; set; }
    public int LinkedProductsCount { get; set; }
    public List<BottleLinkedProductDto> LinkedProducts { get; set; } = new();
    public int DamagedBottles { get; set; }
    public int LostBottles { get; set; }
    public int WithCustomers { get; set; }
    public DateTime LastUpdatedAt { get; set; }
}
