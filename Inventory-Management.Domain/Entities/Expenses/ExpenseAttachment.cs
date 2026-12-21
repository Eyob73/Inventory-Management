using Inventory_Management.Domain.Common;

namespace Inventory_Management.Domain.Entities.Expenses;

public class ExpenseAttachment : IMultiTenant, ISoftDelete, IUserOwnedExpenseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string? OwnerUserId { get; set; }

    public Guid ExpenseId { get; set; }
    public Expense Expense { get; set; } = null!;

    public string FileName { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string StorageProvider { get; set; } = "local";
    public string StoragePath { get; set; } = string.Empty;

    public string? UploadedByUserId { get; set; }
    public string? UploadedByName { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
}

