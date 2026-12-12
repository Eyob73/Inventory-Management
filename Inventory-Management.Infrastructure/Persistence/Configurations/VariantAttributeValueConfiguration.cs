using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class VariantAttributeValueConfiguration : IEntityTypeConfiguration<VariantAttributeValue>
{
    public void Configure(EntityTypeBuilder<VariantAttributeValue> builder)
    {
        builder.HasKey(v => v.Id);

        builder.Property(v => v.Value)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(v => v.NormalizedValue)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(v => v.DisplayOrder)
            .HasDefaultValue(0);

        builder.HasIndex(v => v.VariantAttributeId);

        builder.HasIndex(v => new { v.TenantId, v.VariantAttributeId, v.NormalizedValue })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");
    }
}

