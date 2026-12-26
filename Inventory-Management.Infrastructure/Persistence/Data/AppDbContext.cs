using System.Reflection;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Domain.Common;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;


namespace Inventory_Management.Infrastructure.Persistence.Data;

public class AppDbContext : IdentityDbContext<AppUser>
{
    private readonly ICurrentTenant? _currentTenant;
    private readonly ICurrentExpenseOwner? _currentExpenseOwner;
    private readonly HashSet<object> _permanentDeleteEntities = new(ReferenceEqualityComparer.Instance);

    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        ICurrentTenant? currentTenant = null,
        ICurrentExpenseOwner? currentExpenseOwner = null)
        : base(options)
    {
        _currentTenant = currentTenant;
        _currentExpenseOwner = currentExpenseOwner;
    }

    public void MarkForPermanentDelete<TEntity>(TEntity entity) where TEntity : class
    {
        _permanentDeleteEntities.Add(entity);
    }

    public DbSet<Tenant> Tenants { get; set; }
    public DbSet<Category> Categories { get; set; }
    public DbSet<Customer> Customers { get; set; }
    public DbSet<Product> Products { get; set; }
    public DbSet<VariantAttribute> VariantAttributes { get; set; }
    public DbSet<VariantAttributeValue> VariantAttributeValues { get; set; }
    public DbSet<ProductVariant> ProductVariants { get; set; }
    public DbSet<ProductVariantAttributeValue> ProductVariantAttributeValues { get; set; }
    public DbSet<Purchase> Purchases { get; set; }
    public DbSet<PurchaseItem> PurchaseItems { get; set; }
    public DbSet<Sale> Sales { get; set; }
    public DbSet<SaleItem> SaleItems { get; set; }
    public DbSet<Supplier> Suppliers { get; set; }
    public DbSet<InventoryTransaction> InventoryTransactions { get; set; }
    public DbSet<StockBatch> StockBatches { get; set; }
    public DbSet<StockBatchAllocation> StockBatchAllocations { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }
    public DbSet<Notification> Notifications { get; set; }
    public DbSet<PushSubscription> PushSubscriptions { get; set; }

    public DbSet<BottleType> BottleTypes { get; set; }
    public DbSet<BottleInventory> BottleInventories { get; set; }
    public DbSet<CustomerBottleBalance> CustomerBottleBalances { get; set; }
    public DbSet<BottleTransaction> BottleTransactions { get; set; }

    public DbSet<PaymentDestination> PaymentDestinations { get; set; }
    public DbSet<PaymentVerification> PaymentVerifications { get; set; }

    // Dynamic RBAC Permission Management
    public DbSet<Permission> Permissions { get; set; }
    public DbSet<RolePermission> RolePermissions { get; set; }
    public DbSet<UserPermission> UserPermissions { get; set; }
    public DbSet<PermissionAuditLog> PermissionAuditLogs { get; set; }

    // Independent Expense Tracking Module
    public DbSet<ExpenseCategory> ExpenseCategories { get; set; }
    public DbSet<ExpensePaymentMethod> ExpensePaymentMethods { get; set; }
    public DbSet<Expense> Expenses { get; set; }
    public DbSet<ExpenseAttachment> ExpenseAttachments { get; set; }
    public DbSet<RecurringExpense> RecurringExpenses { get; set; }
    public DbSet<ExpenseBudget> ExpenseBudgets { get; set; }
    public DbSet<ExpenseAuditLog> ExpenseAuditLogs { get; set; }
    public DbSet<ExpenseSettings> ExpenseSettings { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;
            bool isMultiTenant = typeof(IMultiTenant).IsAssignableFrom(clrType);
            bool isSoftDelete = typeof(ISoftDelete).IsAssignableFrom(clrType);

            if (isMultiTenant && isSoftDelete)
            {
                // Combined filter: tenant isolation + soft-delete exclusion
                var method = typeof(AppDbContext)
                    .GetMethod(nameof(SetCombinedQueryFilter), BindingFlags.NonPublic | BindingFlags.Instance)!
                    .MakeGenericMethod(clrType);
                method.Invoke(this, [modelBuilder]);
            }
            else if (isMultiTenant)
            {
                var method = typeof(AppDbContext)
                    .GetMethod(nameof(SetTenantQueryFilter), BindingFlags.NonPublic | BindingFlags.Instance)!
                    .MakeGenericMethod(clrType);
                method.Invoke(this, [modelBuilder]);
            }
            else if (isSoftDelete)
            {
                var method = typeof(AppDbContext)
                    .GetMethod(nameof(SetSoftDeleteQueryFilter), BindingFlags.NonPublic | BindingFlags.Instance)!
                    .MakeGenericMethod(clrType);
                method.Invoke(this, [modelBuilder]);
            }
        }
    }

    private void SetTenantQueryFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, IMultiTenant
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
            e.TenantId == (_currentTenant != null ? _currentTenant.TenantId : null)
            || _currentTenant == null
            || _currentTenant.TenantId == null);
    }

    private void SetCombinedQueryFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, IMultiTenant, ISoftDelete
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
            !e.IsDeleted
            && (e.TenantId == (_currentTenant != null ? _currentTenant.TenantId : null)
                || _currentTenant == null
                || _currentTenant.TenantId == null));
    }

    private void SetSoftDeleteQueryFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ISoftDelete
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(e => !e.IsDeleted);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is IMultiTenant multiTenantEntity && _currentTenant?.TenantId != null)
            {
                if (entry.State == EntityState.Added)
                {
                    if (multiTenantEntity.TenantId != null && multiTenantEntity.TenantId != _currentTenant.TenantId)
                    {
                        throw new UnauthorizedAccessException("Cannot create records for a different tenant.");
                    }
                    multiTenantEntity.TenantId = _currentTenant.TenantId;
                }
                else if (entry.State == EntityState.Modified || entry.State == EntityState.Deleted)
                {
                    var originalTenantId = entry.Property(nameof(IMultiTenant.TenantId)).OriginalValue as Guid?;
                    if (multiTenantEntity.TenantId != _currentTenant.TenantId ||
                        (originalTenantId.HasValue && originalTenantId != _currentTenant.TenantId))
                    {
                        throw new UnauthorizedAccessException("Cannot modify or delete records belonging to a different tenant.");
                    }
                }
            }

            // Defense-in-depth user-level ownership guard for independent Expense Tracker entities
            if (entry.Entity is IUserOwnedExpenseEntity ownedEntity && !string.IsNullOrWhiteSpace(_currentExpenseOwner?.UserId))
            {
                var activeUserId = _currentExpenseOwner.UserId;
                var isSharedDefault =
                    (entry.Entity is ExpenseCategory cat && cat.IsSystemDefault && cat.OwnerUserId == null) ||
                    (entry.Entity is ExpensePaymentMethod pm && pm.IsSystemDefault && pm.OwnerUserId == null);

                if (entry.State == EntityState.Added)
                {
                    if (!isSharedDefault)
                    {
                        if (!string.IsNullOrWhiteSpace(ownedEntity.OwnerUserId) && ownedEntity.OwnerUserId != activeUserId)
                            throw new UnauthorizedAccessException("Cannot create expense records owned by another user.");
                        ownedEntity.OwnerUserId = activeUserId;
                    }
                }
                else if (entry.State == EntityState.Modified || entry.State == EntityState.Deleted)
                {
                    var originalOwnerId = entry.Property(nameof(IUserOwnedExpenseEntity.OwnerUserId)).OriginalValue as string;
                    if (isSharedDefault)
                    {
                        throw new UnauthorizedAccessException("Shared default expense records are read-only.");
                    }
                    if (string.IsNullOrWhiteSpace(originalOwnerId) ||
                        originalOwnerId != activeUserId ||
                        ownedEntity.OwnerUserId != activeUserId)
                    {
                        throw new UnauthorizedAccessException("Cannot modify or delete expense records belonging to another user.");
                    }
                }
            }

            // Convert hard-delete to soft-delete for ISoftDelete entities unless explicitly marked for permanent deletion
            if (entry.State == EntityState.Deleted
                && entry.Entity is ISoftDelete softDeleteEntity
                && !_permanentDeleteEntities.Remove(entry.Entity))
            {
                entry.State = EntityState.Modified;
                softDeleteEntity.IsDeleted = true;
                softDeleteEntity.DeletedAt = now;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}
