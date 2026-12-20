using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class CustomerBottleBalanceConfiguration : IEntityTypeConfiguration<CustomerBottleBalance>
{
    public void Configure(EntityTypeBuilder<CustomerBottleBalance> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property<uint>("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.HasIndex(x => x.TenantId);
        builder.HasIndex(x => new { x.TenantId, x.CustomerId, x.BottleTypeId })
            .IsUnique()
            .HasFilter("\"TenantId\" IS NOT NULL AND \"CustomerId\" IS NOT NULL");
        builder.HasIndex(x => new { x.TenantId, x.BottleTypeId })
            .IsUnique()
            .HasFilter("\"TenantId\" IS NOT NULL AND \"CustomerId\" IS NULL");

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_CustomerBottleBalances_Balance_NonNegative", "\"Balance\" >= 0");
            t.HasCheckConstraint("CK_CustomerBottleBalances_TotalDeposit_NonNegative", "\"TotalDeposit\" >= 0");
        });
        
        builder.HasOne(x => x.Customer)
            .WithMany(x => x.BottleBalances)
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.BottleType)
            .WithMany(x => x.CustomerBottleBalances)
            .HasForeignKey(x => x.BottleTypeId)
            .OnDelete(DeleteBehavior.Restrict);
            
        builder.Property(x => x.TotalDeposit).HasColumnType("decimal(18,2)");
    }
}
