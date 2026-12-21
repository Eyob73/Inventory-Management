using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations.Expenses;

public class ExpenseAuditLogConfiguration : IEntityTypeConfiguration<ExpenseAuditLog>
{
    public void Configure(EntityTypeBuilder<ExpenseAuditLog> builder)
    {
        builder.ToTable("ExpenseAuditLogs");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.OwnerUserId).HasMaxLength(450);
        builder.Property(x => x.EntityType).IsRequired().HasMaxLength(60);
        builder.Property(x => x.Action).IsRequired().HasMaxLength(50);
        builder.Property(x => x.Summary).IsRequired().HasMaxLength(500);
        builder.Property(x => x.ChangesJson).HasColumnType("jsonb");
        builder.Property(x => x.PerformedByUserId).HasMaxLength(450);
        builder.Property(x => x.PerformedByName).HasMaxLength(200);
        builder.Property(x => x.PerformedByRole).HasMaxLength(100);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(x => x.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.TimestampUtc });
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId, x.EntityType, x.EntityId });
    }
}

