using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class SaleItemConfiguration : IEntityTypeConfiguration<SaleItem>
{
    public void Configure(EntityTypeBuilder<SaleItem> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_SaleItems_ReturnedQuantity_Range", "\"ReturnedQuantity\" >= 0 AND \"ReturnedQuantity\" <= \"Quantity\"");
            t.HasCheckConstraint("CK_SaleItems_UnitCost_NonNegative", "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");
        });

        builder.HasKey(si => si.Id);

        builder.Property(si => si.ProductName)
            .HasMaxLength(200);

        builder.Property(si => si.VariantName)
            .HasMaxLength(250);

        builder.Property(si => si.VariantAttributesJson)
            .HasMaxLength(2000);

        builder.Property(si => si.SKU)
            .HasMaxLength(100);

        builder.Property(si => si.UnitPrice)
            .HasColumnType("numeric(18,2)");

        builder.Property(si => si.DiscountAmount)
            .HasColumnType("numeric(18,2)");

        builder.Property(si => si.Subtotal)
            .HasColumnType("numeric(18,2)");

        builder.Property(si => si.TotalPrice)
            .HasColumnType("numeric(18,2)");

        builder.Property(si => si.UnitCost)
            .HasColumnType("numeric(18,2)");

        builder.Property(si => si.TotalCost)
            .HasColumnType("numeric(18,2)");

        builder.Property(si => si.ReturnedQuantity)
            .HasDefaultValue(0);

        builder.Property(si => si.ReturnedTotalCost)
            .HasColumnType("numeric(18,2)")
            .HasDefaultValue(0m);

        builder.Property(si => si.BottleDepositAmount)
            .HasColumnType("numeric(18,2)");

        builder.HasOne(si => si.Sale)
            .WithMany(s => s.SaleItems)
            .HasForeignKey(si => si.SaleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(si => si.Product)
            .WithMany(p => p.SaleItems)
            .HasForeignKey(si => si.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(si => si.ProductVariant)
            .WithMany(v => v.SaleItems)
            .HasForeignKey(si => si.ProductVariantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(si => si.ProductId);
        builder.HasIndex(si => si.ProductVariantId);
        builder.HasIndex(si => si.SaleId);
    }
}
