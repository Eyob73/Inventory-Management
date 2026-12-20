using Inventory_Management.Application.DTOs.SaleItem;

namespace Inventory_Management.Application.DTOs.Sale;

public class CreateSaleDto
{
    public Guid? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string PaymentMethod { get; set; } = "Cash";
    public string? BankName { get; set; }
    public decimal AmountReceived { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal AdditionalBottleDeposit { get; set; }
    public string? Notes { get; set; }
    public List<CreateSaleItemDto> Items { get; set; } = new();

    public Guid? PaymentVerificationId { get; set; }
    public bool VerificationSkipped { get; set; }
    public string? IdempotencyKey { get; set; }
}

public class SaleReturnLineDto
{
    public Guid SaleItemId { get; set; }
    public int Quantity { get; set; }
}

public class SaleReturnRequestDto
{
    public string? Notes { get; set; }
    public List<SaleReturnLineDto> Items { get; set; } = [];
}
