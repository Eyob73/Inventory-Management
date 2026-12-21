using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations.Expenses;

public class ExpenseSettingsConfiguration : IEntityTypeConfiguration<ExpenseSettings>
{
    public void Configure(EntityTypeBuilder<ExpenseSettings> builder)
    {
        builder.ToTable("ExpenseSettings", t =>
        {
            t.HasCheckConstraint(
                "CK_ExpenseSettings_Thresholds_Valid",
                "\"DefaultWarningThresholdPercent\" > 0 AND \"DefaultWarningThresholdPercent\" < \"DefaultCriticalThresholdPercent\" AND \"DefaultCriticalThresholdPercent\" <= 100");
            t.HasCheckConstraint(
                "CK_ExpenseSettings_MaxAttachmentSizeMb_Valid",
                "\"MaxAttachmentSizeMb\" >= 1 AND \"MaxAttachmentSizeMb\" <= 50");
            t.HasCheckConstraint(
                "CK_ExpenseSettings_FiscalYearStartMonth_Valid",
                "\"FiscalYearStartMonth\" >= 1 AND \"FiscalYearStartMonth\" <= 12");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.CurrencyCode).IsRequired().HasMaxLength(10).HasDefaultValue("ETB");
        builder.Property(x => x.DefaultWarningThresholdPercent).HasColumnType("numeric(5,2)").HasDefaultValue(75.00m);
        builder.Property(x => x.DefaultCriticalThresholdPercent).HasColumnType("numeric(5,2)").HasDefaultValue(90.00m);
        builder.Property(x => x.RequireReceiptAboveAmount).HasColumnType("numeric(18,2)");
        builder.Property(x => x.MaxAttachmentSizeMb).HasDefaultValue(10);
        builder.Property(x => x.FiscalYearStartMonth).HasDefaultValue(1);
        builder.Property(x => x.UpdatedByUserId).HasMaxLength(450);

        builder.HasIndex(x => x.TenantId)
            .IsUnique()
            .HasFilter("\"TenantId\" IS NOT NULL");
    }
}

