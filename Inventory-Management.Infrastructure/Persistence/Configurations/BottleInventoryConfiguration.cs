using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class BottleInventoryConfiguration : IEntityTypeConfiguration<BottleInventory>
{
    public void Configure(EntityTypeBuilder<BottleInventory> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property<uint>("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.HasIndex(x => x.TenantId);
        builder.HasIndex(x => new { x.TenantId, x.BottleTypeId })
            .IsUnique()
            .HasFilter("\"TenantId\" IS NOT NULL");

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_BottleInventories_FullBottles_NonNegative", "\"FullBottles\" >= 0");
            t.HasCheckConstraint("CK_BottleInventories_EmptyBottles_NonNegative", "\"EmptyBottles\" >= 0");
            t.HasCheckConstraint("CK_BottleInventories_DamagedBottles_NonNegative", "\"DamagedBottles\" >= 0");
            t.HasCheckConstraint("CK_BottleInventories_LostBottles_NonNegative", "\"LostBottles\" >= 0");
            t.HasCheckConstraint("CK_BottleInventories_WithCustomers_NonNegative", "\"WithCustomers\" >= 0");
        });
        
        builder.HasOne(x => x.BottleType)
            .WithMany(x => x.BottleInventories)
            .HasForeignKey(x => x.BottleTypeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
