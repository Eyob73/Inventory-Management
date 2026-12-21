using Inventory_Management.Domain.Common;
using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Domain.Entities.Expenses;

public class RecurringExpense : IMultiTenant, ISoftDelete, IUserOwnedExpenseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string? OwnerUserId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }

    public Guid? CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }

    public Guid? PaymentMethodId { get; set; }
    public ExpensePaymentMethod? PaymentMethod { get; set; }

    public decimal ExpectedAmount { get; set; }
    public string? PaidTo { get; set; }
    public string? VendorName { get; set; }
    public string? Notes { get; set; }

    public RecurrenceFrequency Frequency { get; set; } = RecurrenceFrequency.Monthly;
    public int IntervalCount { get; set; } = 1;
    public int? CustomIntervalDays { get; set; }

    public DateTime StartDate { get; set; }
    public DateTime NextDueDate { get; set; }
    public DateTime? EndDate { get; set; }
    public DateTime? LastGeneratedDate { get; set; }
    public string? LastGeneratedPeriodKey { get; set; }

    public RecurringExpenseStatus Status { get; set; } = RecurringExpenseStatus.Active;
    public bool AutoGenerate { get; set; } = true;
    public bool AutoMarkPaid { get; set; }
    public bool CatchUpMissedPeriods { get; set; }

    public string? IdempotencyKey { get; set; }

    public string? CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    public ICollection<Expense> GeneratedExpenses { get; set; } = new List<Expense>();
}

