using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory_Management.Infrastructure.Persistence.Configurations;

public class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permissions");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.Code).IsRequired().HasMaxLength(100);
        builder.Property(p => p.Name).IsRequired().HasMaxLength(120);
        builder.Property(p => p.Description).HasMaxLength(300);
        builder.Property(p => p.Category).IsRequired().HasMaxLength(80);
        builder.Property(p => p.CategoryKey).IsRequired().HasMaxLength(50);

        builder.HasIndex(p => p.Code).IsUnique();
        builder.HasIndex(p => new { p.CategoryOrder, p.DisplayOrder });
    }
}

