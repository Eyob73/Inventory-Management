using Inventory_Management.Domain.Common;
using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Domain.Entities.Expenses;

public class Expense : IMultiTenant, ISoftDelete, IUserOwnedExpenseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string? OwnerUserId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }

    public Guid? CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }

    public decimal Amount { get; set; }
    public DateTime ExpenseDate { get; set; } = DateTime.UtcNow;

    public Guid? PaymentMethodId { get; set; }
    public ExpensePaymentMethod? PaymentMethod { get; set; }

    public string? PaymentReference { get; set; }
    public string? PaidTo { get; set; }
    public string? VendorName { get; set; }
    public string? Notes { get; set; }

    public ExpenseStatus Status { get; set; } = ExpenseStatus.Paid;
    public DateTime? PaidAt { get; set; }

    public Guid? RecurringExpenseId { get; set; }
    public RecurringExpense? RecurringExpense { get; set; }
    public string? RecurringPeriodKey { get; set; }

    public string? IdempotencyKey { get; set; }

    public string? CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
    public string? UpdatedByUserId { get; set; }
    public string? UpdatedByName { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    public uint Version { get; set; }

    public ICollection<ExpenseAttachment> Attachments { get; set; } = new List<ExpenseAttachment>();
}

