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

public class ExpenseCategoryService : IExpenseCategoryService
{
    private readonly IExpenseRepository<ExpenseCategory> _categoryRepo;
    private readonly IExpenseRepository<Expense> _expenseRepo;
    private readonly IExpenseRepository<RecurringExpense> _recurringRepo;
    private readonly IExpenseRepository<ExpenseBudget> _budgetRepo;
    private readonly IExpenseDefaultSeederService _seeder;
    private readonly IExpenseAuditService _audit;
    private readonly IExpenseUnitOfWork _unitOfWork;
    private readonly ICurrentTenant _currentTenant;
    private readonly SaveExpenseCategoryValidator _validator = new();

    public ExpenseCategoryService(
        IExpenseRepository<ExpenseCategory> categoryRepo,
        IExpenseRepository<Expense> expenseRepo,
        IExpenseRepository<RecurringExpense> recurringRepo,
        IExpenseRepository<ExpenseBudget> budgetRepo,
        IExpenseDefaultSeederService seeder,
        IExpenseAuditService audit,
        IExpenseUnitOfWork unitOfWork,
        ICurrentTenant currentTenant)
    {
        _categoryRepo = categoryRepo;
        _expenseRepo = expenseRepo;
        _recurringRepo = recurringRepo;
        _budgetRepo = budgetRepo;
        _seeder = seeder;
        _audit = audit;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
    }

    public async Task<List<ExpenseCategoryDto>> GetAllAsync(bool includeInactive = true, CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        await _seeder.EnsureTenantDefaultsAsync(tenantId, cancellationToken);

        var query = _categoryRepo.Query().AsNoTracking().Where(c => c.TenantId == tenantId);
        if (!includeInactive)
            query = query.Where(c => c.IsActive);

        var categories = await query
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name)
            .ToListAsync(cancellationToken);

        var stats = await _expenseRepo.Query().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.CategoryId != null)
            .GroupBy(e => e.CategoryId!.Value)
            .Select(g => new
            {
                CategoryId = g.Key,
                Count = g.Count(),
                Total = g.Where(x => x.Status == ExpenseStatus.Paid).Sum(x => x.Amount)
            })
            .ToDictionaryAsync(x => x.CategoryId, cancellationToken);

        var recurringCounts = await _recurringRepo.Query().AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.CategoryId != null)
            .GroupBy(r => r.CategoryId!.Value)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CategoryId, x => x.Count, cancellationToken);

        var budgetCounts = await _budgetRepo.Query().AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.CategoryId != null)
            .GroupBy(b => b.CategoryId!.Value)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CategoryId, x => x.Count, cancellationToken);

        return categories.Select(c =>
        {
            stats.TryGetValue(c.Id, out var st);
            recurringCounts.TryGetValue(c.Id, out var rc);
            budgetCounts.TryGetValue(c.Id, out var bc);
            return new ExpenseCategoryDto
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                Icon = c.Icon,
                Color = c.Color,
                IsActive = c.IsActive,
                IsSystemDefault = c.IsSystemDefault,
                SortOrder = c.SortOrder,
                ExpenseCount = st?.Count ?? 0,
                TotalAmount = decimal.Round(st?.Total ?? 0m, 2),
                RecurringCount = rc,
                BudgetCount = bc,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt
            };
        }).ToList();
    }

    public async Task<ExpenseCategoryDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var cat = await _categoryRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == id, cancellationToken);
        if (cat == null) return null;

        var expQuery = _expenseRepo.Query().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.CategoryId == id);
        var expCount = await expQuery.CountAsync(cancellationToken);
        var total = await expQuery.Where(e => e.Status == ExpenseStatus.Paid).SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;
        var recCount = await _recurringRepo.Query().AsNoTracking().CountAsync(r => r.TenantId == tenantId && r.CategoryId == id, cancellationToken);
        var budCount = await _budgetRepo.Query().AsNoTracking().CountAsync(b => b.TenantId == tenantId && b.CategoryId == id, cancellationToken);

        return new ExpenseCategoryDto
        {
            Id = cat.Id,
            Name = cat.Name,
            Description = cat.Description,
            Icon = cat.Icon,
            Color = cat.Color,
            IsActive = cat.IsActive,
            IsSystemDefault = cat.IsSystemDefault,
            SortOrder = cat.SortOrder,
            ExpenseCount = expCount,
            TotalAmount = decimal.Round(total, 2),
            RecurringCount = recCount,
            BudgetCount = budCount,
            CreatedAt = cat.CreatedAt,
            UpdatedAt = cat.UpdatedAt
        };
    }

    public async Task<ExpenseCategoryDto> CreateAsync(
        SaveExpenseCategoryDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        await _seeder.EnsureTenantDefaultsAsync(tenantId, cancellationToken);

        var normalized = dto.Name.Trim().ToLowerInvariant();
        var exists = await _categoryRepo.Query().AsNoTracking()
            .AnyAsync(c => c.TenantId == tenantId && c.NormalizedName == normalized, cancellationToken);
        if (exists)
            throw new InvalidOperationException($"Expense category '{dto.Name.Trim()}' already exists.");

        var maxSort = await _categoryRepo.Query().AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .Select(c => (int?)c.SortOrder)
            .MaxAsync(cancellationToken) ?? 0;

        var entity = new ExpenseCategory
        {
            TenantId = tenantId,
            Name = dto.Name.Trim(),
            NormalizedName = normalized,
            Description = dto.Description?.Trim(),
            Icon = string.IsNullOrWhiteSpace(dto.Icon) ? "category" : dto.Icon.Trim(),
            Color = string.IsNullOrWhiteSpace(dto.Color) ? "#41674b" : dto.Color.Trim(),
            IsActive = dto.IsActive,
            IsSystemDefault = false,
            SortOrder = dto.SortOrder > 0 ? dto.SortOrder : maxSort + 1,
            CreatedAt = DateTime.UtcNow
        };

        await _categoryRepo.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "ExpenseCategory", entity.Id, ExpenseAuditActions.Created,
            $"Created expense category '{entity.Name}'", actor, new { entity.Name, entity.Icon, entity.Color, entity.IsActive }, cancellationToken);

        return (await GetByIdAsync(entity.Id, cancellationToken))!;
    }

    public async Task<ExpenseCategoryDto?> UpdateAsync(
        Guid id,
        SaveExpenseCategoryDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var entity = await _categoryRepo.Query()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == id, cancellationToken);
        if (entity == null) return null;

        var normalized = dto.Name.Trim().ToLowerInvariant();
        var duplicate = await _categoryRepo.Query().AsNoTracking()
            .AnyAsync(c => c.TenantId == tenantId && c.Id != id && c.NormalizedName == normalized, cancellationToken);
        if (duplicate)
            throw new InvalidOperationException($"Another expense category named '{dto.Name.Trim()}' already exists.");

        var before = new { entity.Name, entity.Description, entity.Icon, entity.Color, entity.IsActive, entity.SortOrder };

        entity.Name = dto.Name.Trim();
        entity.NormalizedName = normalized;
        entity.Description = dto.Description?.Trim();
        entity.Icon = string.IsNullOrWhiteSpace(dto.Icon) ? entity.Icon : dto.Icon.Trim();
        entity.Color = string.IsNullOrWhiteSpace(dto.Color) ? entity.Color : dto.Color.Trim();
        entity.IsActive = dto.IsActive;
        if (dto.SortOrder > 0) entity.SortOrder = dto.SortOrder;
        entity.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "ExpenseCategory", entity.Id, ExpenseAuditActions.Updated,
            $"Updated expense category '{entity.Name}'", actor,
            new { before, after = new { entity.Name, entity.Description, entity.Icon, entity.Color, entity.IsActive, entity.SortOrder } },
            cancellationToken);

        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    public async Task<ExpenseCategoryDto?> ToggleActiveAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var entity = await _categoryRepo.Query()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == id, cancellationToken);
        if (entity == null) return null;

        entity.IsActive = !entity.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var action = entity.IsActive ? ExpenseAuditActions.Activated : ExpenseAuditActions.Deactivated;
        await _audit.LogAsync(tenantId, "ExpenseCategory", entity.Id, action,
            $"{action} expense category '{entity.Name}'", actor, new { entity.IsActive }, cancellationToken);

        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var entity = await _categoryRepo.Query()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == id, cancellationToken);
        if (entity == null) return false;

        var usedInExpenses = await _expenseRepo.Query().AsNoTracking()
            .AnyAsync(e => e.TenantId == tenantId && e.CategoryId == id, cancellationToken);
        var usedInRecurring = await _recurringRepo.Query().AsNoTracking()
            .AnyAsync(r => r.TenantId == tenantId && r.CategoryId == id, cancellationToken);
        var usedInBudgets = await _budgetRepo.Query().AsNoTracking()
            .AnyAsync(b => b.TenantId == tenantId && b.CategoryId == id, cancellationToken);

        if (usedInExpenses || usedInRecurring || usedInBudgets)
        {
            throw new InvalidOperationException(
                $"Cannot delete category '{entity.Name}' because it is referenced by existing expenses, recurring templates, or budgets. Deactivate it instead.");
        }

        await _categoryRepo.SoftDeleteAsync(entity.Id, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "ExpenseCategory", entity.Id, ExpenseAuditActions.Deleted,
            $"Archived expense category '{entity.Name}'", actor, new { entity.Name }, cancellationToken);

        return true;
    }

    private Guid RequireTenantId()
    {
        if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant context is required.");
        return _currentTenant.TenantId.Value;
    }
}

