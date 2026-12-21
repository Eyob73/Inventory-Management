using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations.Expenses;

public class RecurringExpenseConfiguration : IEntityTypeConfiguration<RecurringExpense>
{
    public void Configure(EntityTypeBuilder<RecurringExpense> builder)
    {
        builder.ToTable("RecurringExpenses", t =>
        {
            t.HasCheckConstraint("CK_RecurringExpenses_ExpectedAmount_Positive", "\"ExpectedAmount\" > 0");
            t.HasCheckConstraint("CK_RecurringExpenses_IntervalCount_Positive", "\"IntervalCount\" > 0");
            t.HasCheckConstraint("CK_RecurringExpenses_CustomIntervalDays_Positive", "\"CustomIntervalDays\" IS NULL OR \"CustomIntervalDays\" > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.OwnerUserId).HasMaxLength(450);
        builder.Property(x => x.Title).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Description).HasMaxLength(2000);
        builder.Property(x => x.ExpectedAmount).HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(x => x.PaidTo).HasMaxLength(200);
        builder.Property(x => x.VendorName).HasMaxLength(200);
        builder.Property(x => x.Notes).HasMaxLength(2000);
        builder.Property(x => x.Frequency).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.LastGeneratedPeriodKey).HasMaxLength(50);
        builder.Property(x => x.IdempotencyKey).HasMaxLength(120);
        builder.Property(x => x.CreatedByUserId).HasMaxLength(450);
        builder.Property(x => x.CreatedByName).HasMaxLength(200);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(x => x.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        builder.HasOne(x => x.Category)
            .WithMany(c => c.RecurringExpenses)
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.PaymentMethod)
            .WithMany(p => p.RecurringExpenses)
            .HasForeignKey(x => x.PaymentMethodId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.Status, x.NextDueDate });
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("IX_RecurringExpenses_TenantId_OwnerUserId_IdempotencyKey")
            .HasFilter("\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");
    }
}

