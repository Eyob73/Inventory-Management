using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class StockBatchConfiguration : IEntityTypeConfiguration<StockBatch>
{
    public void Configure(EntityTypeBuilder<StockBatch> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_StockBatches_InitialQuantity_Positive", "\"InitialQuantity\" > 0");
            t.HasCheckConstraint("CK_StockBatches_RemainingQuantity_Range", "\"RemainingQuantity\" >= 0 AND \"RemainingQuantity\" <= \"InitialQuantity\"");
            t.HasCheckConstraint("CK_StockBatches_UnitCost_NonNegative", "\"UnitCost\" >= 0");
            t.HasCheckConstraint("CK_StockBatches_TotalCost_NonNegative", "\"TotalCost\" >= 0");
        });

        builder.HasKey(sb => sb.Id);

        builder.Property<uint>("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.Property(sb => sb.SourceType)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(sb => sb.BatchNumber)
            .HasMaxLength(80)
            .IsRequired();

        builder.Property(sb => sb.UnitCost)
            .HasColumnType("numeric(18,2)");

        builder.Property(sb => sb.TotalCost)
            .HasColumnType("numeric(18,2)");

        builder.Property(sb => sb.Notes)
            .HasMaxLength(500);

        builder.Property(sb => sb.CreatedBy)
            .HasMaxLength(450);

        builder.HasOne(sb => sb.Product)
            .WithMany()
            .HasForeignKey(sb => sb.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(sb => sb.ProductVariant)
            .WithMany()
            .HasForeignKey(sb => sb.ProductVariantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(sb => sb.PurchaseItem)
            .WithOne(pi => pi.StockBatch)
            .HasForeignKey<StockBatch>(sb => sb.PurchaseItemId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(sb => new { sb.TenantId, sb.ProductId, sb.ProductVariantId, sb.RemainingQuantity, sb.ReceivedAt })
            .HasDatabaseName("IX_StockBatches_FIFO_Lookup");

        builder.HasIndex(sb => sb.PurchaseItemId)
            .IsUnique()
            .HasFilter("\"PurchaseItemId\" IS NOT NULL");

        builder.HasIndex(sb => new { sb.TenantId, sb.SourceType, sb.SourceReferenceId });
        builder.HasIndex(sb => sb.ProductId);
        builder.HasIndex(sb => sb.ProductVariantId);
    }
}

