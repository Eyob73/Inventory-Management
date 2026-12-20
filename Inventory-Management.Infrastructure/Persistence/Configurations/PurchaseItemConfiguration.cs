using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class PurchaseItemConfiguration : IEntityTypeConfiguration<PurchaseItem>
{
    public void Configure(EntityTypeBuilder<PurchaseItem> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_PurchaseItems_ReturnedQuantity_Range", "\"ReturnedQuantity\" >= 0 AND \"ReturnedQuantity\" <= \"Quantity\"");
        });

        builder.HasKey(pi => pi.Id);

        builder.Property(pi => pi.ReturnedQuantity)
            .HasDefaultValue(0);

        builder.Property(pi => pi.UnitCost)
            .HasColumnType("numeric(18,2)");

        builder.Property(pi => pi.TotalCost)
            .HasColumnType("numeric(18,2)");

        builder.Property(pi => pi.VariantName)
            .HasMaxLength(250);

        builder.Property(pi => pi.VariantSKU)
            .HasMaxLength(50);

        builder.Property(pi => pi.VariantAttributesJson)
            .HasMaxLength(2000);

        builder.HasOne(pi => pi.Purchase)
            .WithMany(p => p.PurchaseItems)
            .HasForeignKey(pi => pi.PurchaseId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(pi => pi.Product)
            .WithMany(p => p.PurchaseItems)
            .HasForeignKey(pi => pi.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(pi => pi.ProductVariant)
            .WithMany(v => v.PurchaseItems)
            .HasForeignKey(pi => pi.ProductVariantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(pi => pi.ProductId);
        builder.HasIndex(pi => pi.ProductVariantId);
        builder.HasIndex(pi => pi.PurchaseId);
    }
}
