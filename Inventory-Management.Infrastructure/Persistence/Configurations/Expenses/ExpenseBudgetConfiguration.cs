using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations.Expenses;

public class ExpenseBudgetConfiguration : IEntityTypeConfiguration<ExpenseBudget>
{
    public void Configure(EntityTypeBuilder<ExpenseBudget> builder)
    {
        builder.ToTable("ExpenseBudgets", t =>
        {
            t.HasCheckConstraint("CK_ExpenseBudgets_Amount_Positive", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_ExpenseBudgets_DateRange_Valid", "\"EndDate\" >= \"StartDate\"");
            t.HasCheckConstraint(
                "CK_ExpenseBudgets_Thresholds_Valid",
                "\"WarningThresholdPercent\" > 0 AND \"WarningThresholdPercent\" < \"CriticalThresholdPercent\" AND \"CriticalThresholdPercent\" <= 100");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.OwnerUserId).HasMaxLength(450);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(150);
        builder.Property(x => x.PeriodType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.Amount).HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(x => x.WarningThresholdPercent).HasColumnType("numeric(5,2)").HasDefaultValue(75.00m);
        builder.Property(x => x.CriticalThresholdPercent).HasColumnType("numeric(5,2)").HasDefaultValue(90.00m);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.IdempotencyKey).HasMaxLength(120);
        builder.Property(x => x.CreatedByUserId).HasMaxLength(450);
        builder.Property(x => x.CreatedByName).HasMaxLength(200);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(x => x.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        builder.HasOne(x => x.Category)
            .WithMany(c => c.Budgets)
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.IsActive, x.StartDate, x.EndDate });
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.CategoryId });
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("IX_ExpenseBudgets_TenantId_OwnerUserId_IdempotencyKey")
            .HasFilter("\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");
    }
}

