using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations.Expenses;

public class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.ToTable("Expenses", t =>
        {
            t.HasCheckConstraint("CK_Expenses_Amount_Positive", "\"Amount\" > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.OwnerUserId).HasMaxLength(450);
        builder.Property(x => x.Title).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Description).HasMaxLength(2000);
        builder.Property(x => x.Amount).HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(x => x.PaymentReference).HasMaxLength(150);
        builder.Property(x => x.PaidTo).HasMaxLength(200);
        builder.Property(x => x.VendorName).HasMaxLength(200);
        builder.Property(x => x.Notes).HasMaxLength(2000);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.RecurringPeriodKey).HasMaxLength(50);
        builder.Property(x => x.IdempotencyKey).HasMaxLength(120);
        builder.Property(x => x.CreatedByUserId).HasMaxLength(450);
        builder.Property(x => x.CreatedByName).HasMaxLength(200);
        builder.Property(x => x.UpdatedByUserId).HasMaxLength(450);
        builder.Property(x => x.UpdatedByName).HasMaxLength(200);

        builder.Property(x => x.Version)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(x => x.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        builder.HasOne(x => x.Category)
            .WithMany(c => c.Expenses)
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.PaymentMethod)
            .WithMany(p => p.Expenses)
            .HasForeignKey(x => x.PaymentMethodId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.RecurringExpense)
            .WithMany(r => r.GeneratedExpenses)
            .HasForeignKey(x => x.RecurringExpenseId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.ExpenseDate });
        builder.HasIndex(x => new { x.TenantId, x.ExpenseDate });
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.CategoryId });
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.PaymentMethodId });
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.Status });
        builder.HasIndex(x => new { x.TenantId, x.CreatedByUserId });

        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("IX_Expenses_TenantId_OwnerUserId_IdempotencyKey")
            .HasFilter("\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.RecurringExpenseId, x.RecurringPeriodKey })
            .IsUnique()
            .HasDatabaseName("IX_Expenses_Tenant_Owner_Recurring_Period")
            .HasFilter("\"TenantId\" IS NOT NULL AND \"OwnerUserId\" IS NOT NULL AND \"RecurringExpenseId\" IS NOT NULL AND \"RecurringPeriodKey\" IS NOT NULL");
    }
}

