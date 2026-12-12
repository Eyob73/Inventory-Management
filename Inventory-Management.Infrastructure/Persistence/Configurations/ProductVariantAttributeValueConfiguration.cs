using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class ProductVariantAttributeValueConfiguration : IEntityTypeConfiguration<ProductVariantAttributeValue>
{
    public void Configure(EntityTypeBuilder<ProductVariantAttributeValue> builder)
    {
        builder.HasKey(x => x.Id);

        builder.HasIndex(x => x.TenantId);
        builder.HasIndex(x => x.VariantAttributeValueId);

        builder.HasIndex(x => new { x.ProductVariantId, x.VariantAttributeValueId })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.HasOne(x => x.ProductVariant)
            .WithMany(v => v.VariantAttributeValues)
            .HasForeignKey(x => x.ProductVariantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.VariantAttributeValue)
            .WithMany(v => v.ProductVariantAttributeValues)
            .HasForeignKey(x => x.VariantAttributeValueId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

