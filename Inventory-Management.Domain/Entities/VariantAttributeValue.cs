using Inventory_Management.Domain.Common;

namespace Inventory_Management.Domain.Entities;

public class VariantAttributeValue : IMultiTenant, ISoftDelete
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public Guid VariantAttributeId { get; set; }
    public VariantAttribute? VariantAttribute { get; set; }
    public string Value { get; set; } = string.Empty;
    public string NormalizedValue { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public ICollection<ProductVariantAttributeValue> ProductVariantAttributeValues { get; set; } =
        new List<ProductVariantAttributeValue>();
}

