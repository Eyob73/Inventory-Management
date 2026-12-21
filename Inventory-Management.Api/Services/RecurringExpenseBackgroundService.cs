using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Infrastructure.Persistence.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Api.Services;

public class RecurringExpenseBackgroundService : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(30);

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<RecurringExpenseBackgroundService> _logger;

    public RecurringExpenseBackgroundService(
        IServiceProvider serviceProvider,
        ILogger<RecurringExpenseBackgroundService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessAllTenantsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during scheduled recurring expense processing.");
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ProcessAllTenantsAsync(CancellationToken ct)
    {
        List<Guid> tenantIds;
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Only pick up active templates that have a valid owner (never process orphaned/unowned records!)
            tenantIds = await db.RecurringExpenses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId != null
                            && r.OwnerUserId != null
                            && !r.IsDeleted
                            && r.AutoGenerate
                            && r.Status == Domain.Enums.RecurringExpenseStatus.Active
                            && r.NextDueDate <= DateTime.UtcNow.Date.AddDays(1))
                .Select(r => r.TenantId!.Value)
                .Distinct()
                .ToListAsync(ct);
        }

        foreach (var tenantId in tenantIds)
        {
            if (ct.IsCancellationRequested) break;

            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var currentTenant = scope.ServiceProvider.GetRequiredService<ICurrentTenant>();
            currentTenant.SetTenant(tenantId);

            // Check per-user opt-out settings before running
            var disabledOwners = await db.ExpenseSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(s => s.TenantId == tenantId && s.OwnerUserId != null && !s.AutoGenerateRecurringEnabled)
                .Select(s => s.OwnerUserId!)
                .ToListAsync(ct);

            var ownerIds = await db.RecurringExpenses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == tenantId
                            && r.OwnerUserId != null
                            && !r.IsDeleted
                            && r.AutoGenerate
                            && r.Status == Domain.Enums.RecurringExpenseStatus.Active
                            && r.NextDueDate <= DateTime.UtcNow.Date.AddDays(1))
                .Select(r => r.OwnerUserId!)
                .Distinct()
                .ToListAsync(ct);

            var service = scope.ServiceProvider.GetRequiredService<IRecurringExpenseService>();
            foreach (var ownerUserId in ownerIds.Where(id => !disabledOwners.Contains(id)))
            {
                var ownerCtx = new Application.Common.ExpenseAuthorizationHelper.ExpenseUserContext(
                    ownerUserId,
                    "Recurring Scheduler",
                    "System",
                    false,
                    false,
                    true,
                    []);
                var res = await service.ProcessDueForTenantAsync(tenantId, DateTime.UtcNow, ownerCtx, ct);
                if (res.GeneratedExpensesCount > 0)
                {
                    _logger.LogInformation(
                        "Generated {Count} recurring expense(s) for tenant {TenantId}, owner {OwnerUserId} (skipped {Duplicates} duplicate(s)).",
                        res.GeneratedExpensesCount, tenantId, ownerUserId, res.SkippedDuplicatesCount);
                }
            }
        }
    }
}
