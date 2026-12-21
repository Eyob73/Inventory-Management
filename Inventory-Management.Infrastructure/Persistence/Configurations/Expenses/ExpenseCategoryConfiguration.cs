using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations.Expenses;

public class ExpenseCategoryConfiguration : IEntityTypeConfiguration<ExpenseCategory>
{
    public void Configure(EntityTypeBuilder<ExpenseCategory> builder)
    {
        builder.ToTable("ExpenseCategories");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.OwnerUserId).HasMaxLength(450);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(100);
        builder.Property(x => x.NormalizedName).IsRequired().HasMaxLength(100);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Icon).HasMaxLength(60);
        builder.Property(x => x.Color).HasMaxLength(20);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(x => x.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        // Shared read-only defaults unique per tenant
        builder.HasIndex(x => new { x.TenantId, x.NormalizedName })
            .IsUnique()
            .HasDatabaseName("IX_ExpenseCategories_TenantId_NormalizedName_Default")
            .HasFilter("\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NULL AND \"IsSystemDefault\" = true AND \"IsDeleted\" = false");

        // User-owned custom categories unique per (tenant, user, name)
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.NormalizedName })
            .IsUnique()
            .HasDatabaseName("IX_ExpenseCategories_TenantId_OwnerUserId_NormalizedName")
            .HasFilter("\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IsDeleted\" = false");

        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.IsActive, x.SortOrder });
    }
}

