using Inventory_Management.Domain.Common;

namespace Inventory_Management.Domain.Entities;

public class ProductVariantAttributeValue : IMultiTenant, ISoftDelete
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public Guid ProductVariantId { get; set; }
    public ProductVariant? ProductVariant { get; set; }
    public Guid VariantAttributeValueId { get; set; }
    public VariantAttributeValue? VariantAttributeValue { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

