using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class ProductVariantConfiguration : IEntityTypeConfiguration<ProductVariant>
{
    public void Configure(EntityTypeBuilder<ProductVariant> builder)
    {
        builder.HasKey(pv => pv.Id);

        builder.Property<uint>("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.Property(pv => pv.Name)
            .IsRequired()
            .HasMaxLength(250);

        builder.Property(pv => pv.SKU)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(pv => pv.Barcode)
            .HasMaxLength(50);

        builder.Property(pv => pv.CombinationKey)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(pv => pv.Price)
            .HasColumnType("numeric(18,2)");

        builder.Property(pv => pv.Cost)
            .HasColumnType("numeric(18,2)");

        builder.Property(pv => pv.PurchasePrice)
            .HasColumnType("numeric(18,2)");

        builder.Property(pv => pv.StockQuantity)
            .HasDefaultValue(0);

        builder.Property(pv => pv.MinimumStockLevel)
            .HasDefaultValue(0);

        builder.Property(pv => pv.ReorderLevel)
            .HasDefaultValue(0);

        builder.Property(pv => pv.ImageUrl)
            .HasMaxLength(500);

        builder.Property(pv => pv.IsActive)
            .HasDefaultValue(true);

        builder.HasIndex(pv => pv.ProductId);
        builder.HasIndex(pv => pv.TenantId);

        builder.HasIndex(pv => new { pv.TenantId, pv.SKU })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.HasIndex(pv => new { pv.TenantId, pv.Barcode })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false AND \"Barcode\" IS NOT NULL");

        builder.HasIndex(pv => new { pv.TenantId, pv.ProductId, pv.CombinationKey })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.HasOne(pv => pv.Product)
            .WithMany(p => p.Variants)
            .HasForeignKey(pv => pv.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

