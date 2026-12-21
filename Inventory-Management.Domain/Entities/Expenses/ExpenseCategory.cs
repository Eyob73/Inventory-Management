using Inventory_Management.Domain.Common;

namespace Inventory_Management.Domain.Entities.Expenses;

public class ExpenseCategory : IMultiTenant, ISoftDelete, IUserOwnedExpenseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string? OwnerUserId { get; set; }

    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Icon { get; set; } = "category";
    public string? Color { get; set; } = "#41674b";
    public bool IsActive { get; set; } = true;
    public bool IsSystemDefault { get; set; }
    public int SortOrder { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    public ICollection<Expense> Expenses { get; set; } = new List<Expense>();
    public ICollection<RecurringExpense> RecurringExpenses { get; set; } = new List<RecurringExpense>();
    public ICollection<ExpenseBudget> Budgets { get; set; } = new List<ExpenseBudget>();
}

