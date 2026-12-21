using FluentValidation;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Repositories.Expenses;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Application.Validators.Expenses;
using Inventory_Management.Domain.Entities.Expenses;
using Inventory_Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services.Expenses;

public class ExpenseBudgetService : IExpenseBudgetService
{
    private sealed record ExpenseLite(Guid? CategoryId, decimal Amount, DateTime ExpenseDate, ExpenseStatus Status);
    private readonly SaveExpenseBudgetValidator _validator = new();

    private readonly IExpenseRepository<ExpenseBudget> _budgetRepo;
    private readonly IExpenseRepository<Expense> _expenseRepo;
    private readonly IExpenseRepository<ExpenseCategory> _categoryRepo;
    private readonly IExpenseRepository<ExpenseSettings> _settingsRepo;
    private readonly IExpenseAuditService _audit;
    private readonly IExpenseUnitOfWork _unitOfWork;
    private readonly ICurrentTenant _currentTenant;

    public ExpenseBudgetService(
        IExpenseRepository<ExpenseBudget> budgetRepo,
        IExpenseRepository<Expense> expenseRepo,
        IExpenseRepository<ExpenseCategory> categoryRepo,
        IExpenseRepository<ExpenseSettings> settingsRepo,
        IExpenseAuditService audit,
        IExpenseUnitOfWork unitOfWork,
        ICurrentTenant currentTenant)
    {
        _budgetRepo = budgetRepo;
        _expenseRepo = expenseRepo;
        _categoryRepo = categoryRepo;
        _settingsRepo = settingsRepo;
        _audit = audit;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
    }

    public async Task<List<ExpenseBudgetDto>> GetAllAsync(
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        Guid? categoryId = null,
        BudgetPeriodType? periodType = null,
        bool activeOnly = false,
        DateTime? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);

        var query = _budgetRepo.Query().AsNoTracking()
            .Include(b => b.Category)
            .Where(b => b.TenantId == tenantId && b.OwnerUserId == ownerUserId);

        if (categoryId.HasValue)
            query = query.Where(b => b.CategoryId == categoryId.Value);
        if (periodType.HasValue)
            query = query.Where(b => b.PeriodType == periodType.Value);
        if (activeOnly)
            query = query.Where(b => b.IsActive);
        if (referenceDate.HasValue)
        {
            var refStart = ExpenseDateRangeHelper.StartOfDay(referenceDate.Value);
            query = query.Where(b => b.StartDate <= refStart && b.EndDate >= refStart);
        }

        var budgets = await query
            .OrderByDescending(b => b.IsActive)
            .ThenByDescending(b => b.EndDate)
            .ThenBy(b => b.Name)
            .ToListAsync(cancellationToken);

        if (budgets.Count == 0) return [];

        var minStart = budgets.Min(b => b.StartDate);
        var maxEnd = budgets.Max(b => b.EndDate);

        // Strictly THIS user's actual recorded expenses — never another user's & never recurring templates!
        var expenses = await _expenseRepo.Query().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.ExpenseDate >= minStart && e.ExpenseDate <= maxEnd)
            .Select(e => new ExpenseLite(e.CategoryId, e.Amount, e.ExpenseDate, e.Status))
            .ToListAsync(cancellationToken);

        return budgets.Select(b => CalculateBudgetDto(b, expenses)).ToList();
    }

    public async Task<ExpenseBudgetDto?> GetByIdAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var budget = await _budgetRepo.Query().AsNoTracking()
            .Include(b => b.Category)
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.OwnerUserId == ownerUserId && b.Id == id, cancellationToken);
        if (budget == null) return null;

        var expenses = await _expenseRepo.Query().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.ExpenseDate >= budget.StartDate && e.ExpenseDate <= budget.EndDate)
            .Select(e => new ExpenseLite(e.CategoryId, e.Amount, e.ExpenseDate, e.Status))
            .ToListAsync(cancellationToken);

        return CalculateBudgetDto(budget, expenses);
    }

    public async Task<ExpenseBudgetDto> CreateAsync(
        SaveExpenseBudgetDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var cleanKey = string.IsNullOrWhiteSpace(dto.IdempotencyKey) ? null : dto.IdempotencyKey.Trim();
        if (cleanKey != null)
        {
            var existing = await _budgetRepo.Query().AsNoTracking()
                .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.OwnerUserId == ownerUserId && b.IdempotencyKey == cleanKey, cancellationToken);
            if (existing != null)
                return (await GetByIdAsync(existing.Id, actor, cancellationToken))!;
        }

        if (dto.CategoryId.HasValue)
        {
            var catAllowed = await _categoryRepo.Query().AsNoTracking()
                .AnyAsync(c => c.TenantId == tenantId && c.Id == dto.CategoryId.Value &&
                               (c.OwnerUserId == ownerUserId || (c.OwnerUserId == null && c.IsSystemDefault)), cancellationToken);
            if (!catAllowed)
                throw new ArgumentException("Selected expense category was not found or belongs to another user.");
        }

        var settings = await _settingsRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.OwnerUserId == ownerUserId, cancellationToken);

        var warn = decimal.Round(dto.WarningThresholdPercent ?? settings?.DefaultWarningThresholdPercent ?? 75m, 2);
        var crit = decimal.Round(dto.CriticalThresholdPercent ?? settings?.DefaultCriticalThresholdPercent ?? 90m, 2);
        if (warn >= crit)
            throw new ArgumentException("Warning threshold percent must be less than critical threshold percent.");

        var entity = new ExpenseBudget
        {
            TenantId = tenantId,
            OwnerUserId = ownerUserId,
            Name = dto.Name.Trim(),
            CategoryId = dto.CategoryId,
            PeriodType = dto.PeriodType,
            Amount = decimal.Round(dto.Amount, 2, MidpointRounding.AwayFromZero),
            StartDate = ExpenseDateRangeHelper.StartOfDay(dto.StartDate),
            EndDate = ExpenseDateRangeHelper.EndOfDay(dto.EndDate),
            WarningThresholdPercent = warn,
            CriticalThresholdPercent = crit,
            IsActive = dto.IsActive,
            Notes = dto.Notes?.Trim(),
            IdempotencyKey = cleanKey,
            CreatedByUserId = ownerUserId,
            CreatedByName = actor.DisplayName,
            CreatedAt = DateTime.UtcNow
        };

        await _budgetRepo.AddAsync(entity, cancellationToken);
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (cleanKey != null)
        {
            var existing = await _budgetRepo.Query().AsNoTracking()
                .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.OwnerUserId == ownerUserId && b.IdempotencyKey == cleanKey, cancellationToken);
            if (existing != null)
                return (await GetByIdAsync(existing.Id, actor, cancellationToken))!;
            throw;
        }

        await _audit.LogAsync(tenantId, ownerUserId, "ExpenseBudget", entity.Id, ExpenseAuditActions.Created,
            $"Created budget '{entity.Name}' for {entity.Amount:N2}", actor,
            new { entity.Name, entity.Amount, entity.CategoryId, entity.PeriodType, entity.StartDate, entity.EndDate },
            cancellationToken);

        return (await GetByIdAsync(entity.Id, actor, cancellationToken))!;
    }

    public async Task<ExpenseBudgetDto?> UpdateAsync(
        Guid id,
        SaveExpenseBudgetDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var entity = await _budgetRepo.Query()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.OwnerUserId == ownerUserId && b.Id == id, cancellationToken);
        if (entity == null) return null;

        if (dto.CategoryId.HasValue)
        {
            var catAllowed = await _categoryRepo.Query().AsNoTracking()
                .AnyAsync(c => c.TenantId == tenantId && c.Id == dto.CategoryId.Value &&
                               (c.OwnerUserId == ownerUserId || (c.OwnerUserId == null && c.IsSystemDefault)), cancellationToken);
            if (!catAllowed)
                throw new ArgumentException("Selected expense category was not found or belongs to another user.");
        }

        var warn = decimal.Round(dto.WarningThresholdPercent ?? entity.WarningThresholdPercent, 2);
        var crit = decimal.Round(dto.CriticalThresholdPercent ?? entity.CriticalThresholdPercent, 2);
        if (warn >= crit)
            throw new ArgumentException("Warning threshold percent must be less than critical threshold percent.");

        entity.Name = dto.Name.Trim();
        entity.CategoryId = dto.CategoryId;
        entity.PeriodType = dto.PeriodType;
        entity.Amount = decimal.Round(dto.Amount, 2, MidpointRounding.AwayFromZero);
        entity.StartDate = ExpenseDateRangeHelper.StartOfDay(dto.StartDate);
        entity.EndDate = ExpenseDateRangeHelper.EndOfDay(dto.EndDate);
        entity.WarningThresholdPercent = warn;
        entity.CriticalThresholdPercent = crit;
        entity.IsActive = dto.IsActive;
        entity.Notes = dto.Notes?.Trim();
        entity.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, ownerUserId, "ExpenseBudget", entity.Id, ExpenseAuditActions.Updated,
            $"Updated budget '{entity.Name}' ({entity.Amount:N2})", actor,
            new { entity.Amount, entity.StartDate, entity.EndDate, entity.WarningThresholdPercent, entity.CriticalThresholdPercent, entity.IsActive },
            cancellationToken);

        return await GetByIdAsync(entity.Id, actor, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var entity = await _budgetRepo.Query()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.OwnerUserId == ownerUserId && b.Id == id, cancellationToken);
        if (entity == null) return false;

        await _budgetRepo.SoftDeleteAsync(entity.Id, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, ownerUserId, "ExpenseBudget", entity.Id, ExpenseAuditActions.Deleted,
            $"Deleted budget '{entity.Name}'", actor, new { entity.Name, entity.Amount }, cancellationToken);

        return true;
    }

    public async Task<ExpenseBudgetSummaryDto> GetSummaryAsync(
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        DateTime? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        var all = await GetAllAsync(actor, activeOnly: false, cancellationToken: cancellationToken);
        var refDay = ExpenseDateRangeHelper.StartOfDay(referenceDate ?? DateTime.UtcNow);
        var active = all.Where(b => b.IsActive && b.StartDate <= refDay.AddDays(1).AddTicks(-1) && b.EndDate >= refDay).ToList();

        var overall = active.Where(b => b.CategoryId == null).ToList();
        var basis = overall.Count > 0 ? overall : active;
        var totalBudget = basis.Sum(b => b.Amount);
        var totalSpent = basis.Sum(b => b.ActualSpent);

        return new ExpenseBudgetSummaryDto
        {
            TotalBudgets = all.Count,
            ActiveBudgets = active.Count,
            NormalCount = active.Count(b => b.AlertLevel == BudgetAlertLevel.Normal),
            WarningCount = active.Count(b => b.AlertLevel == BudgetAlertLevel.Warning),
            CriticalCount = active.Count(b => b.AlertLevel == BudgetAlertLevel.Critical),
            ExceededCount = active.Count(b => b.AlertLevel == BudgetAlertLevel.Exceeded),
            TotalBudgetedAmount = decimal.Round(totalBudget, 2),
            TotalActualSpent = decimal.Round(totalSpent, 2),
            TotalRemaining = decimal.Round(totalBudget - totalSpent, 2),
            OverallUtilizationPercent = totalBudget > 0 ? decimal.Round((totalSpent / totalBudget) * 100m, 2) : 0m,
            Alerts = active
                .Where(b => b.AlertLevel != BudgetAlertLevel.Normal)
                .OrderByDescending(b => b.UtilizationPercent)
                .ToList()
        };
    }

    private static ExpenseBudgetDto CalculateBudgetDto(ExpenseBudget b, IReadOnlyList<ExpenseLite> expenses)
    {
        var matched = expenses
            .Where(e => e.ExpenseDate >= b.StartDate
                        && e.ExpenseDate <= b.EndDate
                        && (b.CategoryId == null || e.CategoryId == b.CategoryId))
            .ToList();

        decimal actualSpent = 0m;
        decimal unpaidScheduled = 0m;
        int paidCount = 0;

        foreach (var e in matched)
        {
            if (e.Status == ExpenseStatus.Paid)
            {
                actualSpent += e.Amount;
                paidCount++;
            }
            else if (e.Status == ExpenseStatus.Unpaid)
            {
                unpaidScheduled += e.Amount;
            }
        }

        actualSpent = decimal.Round(actualSpent, 2);
        unpaidScheduled = decimal.Round(unpaidScheduled, 2);
        var remaining = decimal.Round(b.Amount - actualSpent, 2);
        var utilization = b.Amount > 0 ? decimal.Round((actualSpent / b.Amount) * 100m, 2) : 0m;

        var alertLevel = actualSpent > b.Amount
            ? BudgetAlertLevel.Exceeded
            : utilization >= b.CriticalThresholdPercent
                ? BudgetAlertLevel.Critical
                : utilization >= b.WarningThresholdPercent
                    ? BudgetAlertLevel.Warning
                    : BudgetAlertLevel.Normal;

        return new ExpenseBudgetDto
        {
            Id = b.Id,
            Name = b.Name,
            CategoryId = b.CategoryId,
            CategoryName = b.Category?.Name ?? "All Categories",
            CategoryColor = b.Category?.Color,
            CategoryIcon = b.Category?.Icon ?? "pie_chart",
            PeriodType = b.PeriodType,
            Amount = decimal.Round(b.Amount, 2),
            StartDate = b.StartDate,
            EndDate = b.EndDate,
            WarningThresholdPercent = b.WarningThresholdPercent,
            CriticalThresholdPercent = b.CriticalThresholdPercent,
            IsActive = b.IsActive,
            Notes = b.Notes,
            ActualSpent = actualSpent,
            UnpaidScheduledInPeriod = unpaidScheduled,
            RemainingAmount = remaining,
            UtilizationPercent = utilization,
            AlertLevel = alertLevel,
            IsExceeded = actualSpent > b.Amount,
            TransactionCount = paidCount,
            CreatedByName = b.CreatedByName,
            IdempotencyKey = b.IdempotencyKey,
            CreatedAt = b.CreatedAt,
            UpdatedAt = b.UpdatedAt
        };
    }

    private Guid RequireTenantId()
    {
        if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant context is required.");
        return _currentTenant.TenantId.Value;
    }
}
