using Inventory_Management.Domain.Common;

namespace Inventory_Management.Domain.Entities;

public class VariantAttribute : IMultiTenant, ISoftDelete
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public ICollection<VariantAttributeValue> Values { get; set; } = new List<VariantAttributeValue>();
}

