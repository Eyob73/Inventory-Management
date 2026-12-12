using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class VariantAttributeConfiguration : IEntityTypeConfiguration<VariantAttribute>
{
    public void Configure(EntityTypeBuilder<VariantAttribute> builder)
    {
        builder.HasKey(a => a.Id);

        builder.Property(a => a.Name)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(a => a.NormalizedName)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(a => a.DisplayOrder)
            .HasDefaultValue(0);

        builder.HasIndex(a => new { a.TenantId, a.NormalizedName })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.HasMany(a => a.Values)
            .WithOne(v => v.VariantAttribute)
            .HasForeignKey(v => v.VariantAttributeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

