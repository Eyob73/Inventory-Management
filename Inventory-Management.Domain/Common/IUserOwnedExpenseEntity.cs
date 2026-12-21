namespace Inventory_Management.Domain.Common;

/// <summary>
/// Marker interface for independent Expense Tracker entities scoped to an individual user owner
/// in addition to tenant isolation (IMultiTenant).
/// </summary>
public interface IUserOwnedExpenseEntity
{
    string? OwnerUserId { get; set; }
}

