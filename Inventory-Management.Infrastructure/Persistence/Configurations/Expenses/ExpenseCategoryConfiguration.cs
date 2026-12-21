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

        builder.Property(x => x.Name).IsRequired().HasMaxLength(100);
        builder.Property(x => x.NormalizedName).IsRequired().HasMaxLength(100);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Icon).HasMaxLength(60);
        builder.Property(x => x.Color).HasMaxLength(20);

        builder.HasIndex(x => new { x.TenantId, x.NormalizedName })
            .IsUnique()
            .HasFilter("\"TenantId\" IS NOT NULL AND \"IsDeleted\" = false");

        builder.HasIndex(x => new { x.TenantId, x.IsActive, x.SortOrder });
    }
}

