using Inventory_Management.Domain.Common;

namespace Inventory_Management.Domain.Entities.Expenses;

public class ExpenseSettings : IMultiTenant, IUserOwnedExpenseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string? OwnerUserId { get; set; }

    public string CurrencyCode { get; set; } = "ETB";
    public decimal DefaultWarningThresholdPercent { get; set; } = 75.00m;
    public decimal DefaultCriticalThresholdPercent { get; set; } = 90.00m;
    public bool AutoGenerateRecurringEnabled { get; set; } = true;
    public bool DefaultRecurringCatchUpMissed { get; set; }
    public bool RequireCategory { get; set; }
    public bool RequirePaymentMethod { get; set; }
    public decimal? RequireReceiptAboveAmount { get; set; }
    public int MaxAttachmentSizeMb { get; set; } = 10;
    public int FiscalYearStartMonth { get; set; } = 1;

    public string? UpdatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

