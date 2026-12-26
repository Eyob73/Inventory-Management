using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class PermissionAuditLogConfiguration : IEntityTypeConfiguration<PermissionAuditLog>
{
    public void Configure(EntityTypeBuilder<PermissionAuditLog> builder)
    {
        builder.ToTable("PermissionAuditLogs");
        builder.HasKey(l => l.Id);

        builder.Property(l => l.ActorUserId).IsRequired().HasMaxLength(450);
        builder.Property(l => l.ActorName).IsRequired().HasMaxLength(200);
        builder.Property(l => l.ActorEmail).HasMaxLength(256);
        builder.Property(l => l.TargetType).IsRequired().HasMaxLength(20);
        builder.Property(l => l.TargetUserId).HasMaxLength(450);
        builder.Property(l => l.TargetUserName).HasMaxLength(200);
        builder.Property(l => l.TargetRoleId).HasMaxLength(450);
        builder.Property(l => l.TargetRoleName).HasMaxLength(100);
        builder.Property(l => l.PermissionCode).IsRequired().HasMaxLength(100);
        builder.Property(l => l.Action).IsRequired().HasMaxLength(40);
        builder.Property(l => l.PreviousState).HasMaxLength(40);
        builder.Property(l => l.NewState).HasMaxLength(40);
        builder.Property(l => l.Reason).HasMaxLength(300);

        builder.HasIndex(l => new { l.TenantId, l.CreatedAt });
        builder.HasIndex(l => new { l.TargetUserId, l.CreatedAt });
        builder.HasIndex(l => new { l.TargetRoleId, l.CreatedAt });
    }
}

