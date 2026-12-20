using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class StockBatchAllocationConfiguration : IEntityTypeConfiguration<StockBatchAllocation>
{
    public void Configure(EntityTypeBuilder<StockBatchAllocation> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_StockBatchAllocations_Quantity_Positive", "\"Quantity\" > 0");
            t.HasCheckConstraint("CK_StockBatchAllocations_UnitCost_NonNegative", "\"UnitCost\" >= 0");
            t.HasCheckConstraint("CK_StockBatchAllocations_TotalCost_NonNegative", "\"TotalCost\" >= 0");
            t.HasCheckConstraint("CK_StockBatchAllocations_ReversedQuantity_Range", "\"ReversedQuantity\" >= 0 AND \"ReversedQuantity\" <= \"Quantity\"");
        });

        builder.HasKey(a => a.Id);

        builder.Property<uint>("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.Property(a => a.AllocationType)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(a => a.UnitCost)
            .HasColumnType("numeric(18,2)");

        builder.Property(a => a.TotalCost)
            .HasColumnType("numeric(18,2)");

        builder.HasOne(a => a.StockBatch)
            .WithMany(sb => sb.Allocations)
            .HasForeignKey(a => a.StockBatchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.InventoryTransaction)
            .WithMany()
            .HasForeignKey(a => a.InventoryTransactionId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(a => a.SaleItem)
            .WithMany(si => si.BatchAllocations)
            .HasForeignKey(a => a.SaleItemId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(a => a.StockBatchId);
        builder.HasIndex(a => a.SaleItemId);
        builder.HasIndex(a => a.InventoryTransactionId);
        builder.HasIndex(a => new { a.TenantId, a.AllocationType });
    }
}

