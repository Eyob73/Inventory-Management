using Inventory_Management.Domain.Common;
using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Domain.Entities.Expenses;

public class ExpenseBudget : IMultiTenant, ISoftDelete, IUserOwnedExpenseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string? OwnerUserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid? CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }

    public BudgetPeriodType PeriodType { get; set; } = BudgetPeriodType.Monthly;
    public decimal Amount { get; set; }

    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }

    public decimal WarningThresholdPercent { get; set; } = 75.00m;
    public decimal CriticalThresholdPercent { get; set; } = 90.00m;

    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    public string? IdempotencyKey { get; set; }

    public string? CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
}

