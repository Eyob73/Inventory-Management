using Inventory_Management.Domain.Common;

namespace Inventory_Management.Domain.Entities.Expenses;

public class ExpenseAuditLog : IMultiTenant, IUserOwnedExpenseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string? OwnerUserId { get; set; }

    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string? ChangesJson { get; set; }

    public string? PerformedByUserId { get; set; }
    public string? PerformedByName { get; set; }
    public string? PerformedByRole { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}

