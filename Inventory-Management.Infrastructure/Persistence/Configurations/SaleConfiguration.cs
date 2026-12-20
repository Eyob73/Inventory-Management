using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    public void Configure(EntityTypeBuilder<Sale> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Sales_ReturnedAmount_NonNegative", "\"ReturnedAmount\" >= 0");
        });

        builder.HasKey(s => s.Id);

        builder.Property(s => s.SaleNumber)
            .HasMaxLength(64)
            .IsRequired();

        builder.HasIndex(s => s.SaleNumber)
            .IsUnique();

        builder.HasIndex(s => s.SaleDate);
        builder.HasIndex(s => s.Status);
        builder.HasIndex(s => s.CustomerId);

        builder.Property(s => s.Subtotal)
            .HasColumnType("numeric(18,2)");

        builder.Property(s => s.DiscountAmount)
            .HasColumnType("numeric(18,2)");

        builder.Property(s => s.TaxAmount)
            .HasColumnType("numeric(18,2)");

        builder.Property(s => s.TotalAmount)
            .HasColumnType("numeric(18,2)");

        builder.Property(s => s.ReturnedAmount)
            .HasColumnType("numeric(18,2)")
            .HasDefaultValue(0m);

        builder.Property(s => s.IdempotencyKey)
            .HasMaxLength(128);

        builder.HasIndex(s => new { s.TenantId, s.IdempotencyKey })
            .IsUnique()
            .HasFilter("\"TenantId\" IS NOT NULL AND \"IdempotencyKey\" IS NOT NULL");

        builder.HasIndex(s => s.TenantId);

        builder.Property(s => s.TotalBottleDeposit)
            .HasColumnType("numeric(18,2)");

        builder.Property(s => s.AdditionalBottleDeposit)
            .HasColumnType("numeric(18,2)");

        builder.Property(s => s.AmountReceived)
            .HasColumnType("numeric(18,2)");

        builder.Property(s => s.ChangeAmount)
            .HasColumnType("numeric(18,2)");

        builder.Property(s => s.PaymentMethod)
            .HasMaxLength(50);

        builder.Property(s => s.Status)
            .HasMaxLength(50);

        builder.Property(s => s.CustomerName)
            .HasMaxLength(200);

        builder.Property(s => s.CashierName)
            .HasMaxLength(200);

        builder.Property(s => s.PaymentVerificationStatus)
            .HasMaxLength(50);

        builder.HasOne(s => s.PaymentVerification)
            .WithMany()
            .HasForeignKey(s => s.PaymentVerificationId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(s => s.Customer)
            .WithMany(c => c.Sales)
            .HasForeignKey(s => s.CustomerId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(s => s.SaleItems)
            .WithOne(si => si.Sale)
            .HasForeignKey(si => si.SaleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
