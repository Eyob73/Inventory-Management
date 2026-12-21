using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.HasKey(p => p.Id);

        builder.Property<uint>("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.Property(p => p.Name)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(p => p.SKU)
            .IsRequired()
            .HasMaxLength(50);

        builder.HasIndex(p => new { p.TenantId, p.SKU })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.HasIndex(p => p.TenantId);

        builder.Property(p => p.Barcode)
            .HasMaxLength(50);

        // Case-insensitive active unique index on (TenantId, Barcode) is managed via
        // PostgreSQL expression index in migration FixDuplicateConstraintsAndIsolation.
        // Note: (TenantId, SKU) retains its existing index to preserve legacy case-distinct SKUs.

        builder.HasIndex(p => p.CategoryId);
        builder.HasIndex(p => p.SupplierId);

        builder.Property(p => p.Description)
            .HasMaxLength(1000);

        builder.Property(p => p.Price)
            .HasColumnType("numeric(18,2)");

        builder.Property(p => p.Cost)
            .HasColumnType("numeric(18,2)");

        builder.Property(p => p.MinimumStock)
            .HasDefaultValue(0);

        builder.Property(p => p.ReorderLevel)
            .HasDefaultValue(0);

        builder.Property(p => p.HasVariants)
            .HasDefaultValue(false);

        builder.Property(p => p.IsActive)
            .HasDefaultValue(true);

        builder.HasOne(p => p.Category)
            .WithMany(c => c.Products)
            .HasForeignKey(p => p.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.BottleType)
            .WithMany(b => b.Products)
            .HasForeignKey(p => p.BottleTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.Supplier)
            .WithMany(s => s.Products)
            .HasForeignKey(p => p.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
