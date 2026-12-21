using System.Text.RegularExpressions;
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

public partial class ExpensePaymentMethodService : IExpensePaymentMethodService
{
    private readonly IExpenseRepository<ExpensePaymentMethod> _methodRepo;
    private readonly IExpenseRepository<Expense> _expenseRepo;
    private readonly IExpenseRepository<RecurringExpense> _recurringRepo;
    private readonly IExpenseDefaultSeederService _seeder;
    private readonly IExpenseAuditService _audit;
    private readonly IExpenseUnitOfWork _unitOfWork;
    private readonly ICurrentTenant _currentTenant;
    private readonly SaveExpensePaymentMethodValidator _validator = new();

    public ExpensePaymentMethodService(
        IExpenseRepository<ExpensePaymentMethod> methodRepo,
        IExpenseRepository<Expense> expenseRepo,
        IExpenseRepository<RecurringExpense> recurringRepo,
        IExpenseDefaultSeederService seeder,
        IExpenseAuditService audit,
        IExpenseUnitOfWork unitOfWork,
        ICurrentTenant currentTenant)
    {
        _methodRepo = methodRepo;
        _expenseRepo = expenseRepo;
        _recurringRepo = recurringRepo;
        _seeder = seeder;
        _audit = audit;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
    }

    public async Task<List<ExpensePaymentMethodDto>> GetAllAsync(bool includeInactive = true, CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        await _seeder.EnsureTenantDefaultsAsync(tenantId, cancellationToken);

        var query = _methodRepo.Query().AsNoTracking().Where(m => m.TenantId == tenantId);
        if (!includeInactive)
            query = query.Where(m => m.IsActive);

        var methods = await query
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.Name)
            .ToListAsync(cancellationToken);

        var stats = await _expenseRepo.Query().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.PaymentMethodId != null)
            .GroupBy(e => e.PaymentMethodId!.Value)
            .Select(g => new
            {
                MethodId = g.Key,
                Count = g.Count(),
                Total = g.Where(x => x.Status == ExpenseStatus.Paid).Sum(x => x.Amount)
            })
            .ToDictionaryAsync(x => x.MethodId, cancellationToken);

        return methods.Select(m =>
        {
            stats.TryGetValue(m.Id, out var st);
            return new ExpensePaymentMethodDto
            {
                Id = m.Id,
                Name = m.Name,
                Code = m.Code,
                Description = m.Description,
                Icon = m.Icon,
                RequiresReference = m.RequiresReference,
                IsActive = m.IsActive,
                IsSystemDefault = m.IsSystemDefault,
                SortOrder = m.SortOrder,
                ExpenseCount = st?.Count ?? 0,
                TotalAmount = decimal.Round(st?.Total ?? 0m, 2),
                CreatedAt = m.CreatedAt,
                UpdatedAt = m.UpdatedAt
            };
        }).ToList();
    }

    public async Task<ExpensePaymentMethodDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var method = await _methodRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == id, cancellationToken);
        if (method == null) return null;

        var expQuery = _expenseRepo.Query().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.PaymentMethodId == id);
        var expCount = await expQuery.CountAsync(cancellationToken);
        var total = await expQuery.Where(e => e.Status == ExpenseStatus.Paid).SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        return new ExpensePaymentMethodDto
        {
            Id = method.Id,
            Name = method.Name,
            Code = method.Code,
            Description = method.Description,
            Icon = method.Icon,
            RequiresReference = method.RequiresReference,
            IsActive = method.IsActive,
            IsSystemDefault = method.IsSystemDefault,
            SortOrder = method.SortOrder,
            ExpenseCount = expCount,
            TotalAmount = decimal.Round(total, 2),
            CreatedAt = method.CreatedAt,
            UpdatedAt = method.UpdatedAt
        };
    }

    public async Task<ExpensePaymentMethodDto> CreateAsync(
        SaveExpensePaymentMethodDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        await _seeder.EnsureTenantDefaultsAsync(tenantId, cancellationToken);

        var normalized = dto.Name.Trim().ToLowerInvariant();
        var exists = await _methodRepo.Query().AsNoTracking()
            .AnyAsync(m => m.TenantId == tenantId && m.NormalizedName == normalized, cancellationToken);
        if (exists)
            throw new InvalidOperationException($"Payment method '{dto.Name.Trim()}' already exists.");

        var maxSort = await _methodRepo.Query().AsNoTracking()
            .Where(m => m.TenantId == tenantId)
            .Select(m => (int?)m.SortOrder)
            .MaxAsync(cancellationToken) ?? 0;

        var code = string.IsNullOrWhiteSpace(dto.Code)
            ? NonAlphaNumRegex().Replace(normalized, "_").Trim('_')
            : dto.Code.Trim().ToLowerInvariant();

        var entity = new ExpensePaymentMethod
        {
            TenantId = tenantId,
            Name = dto.Name.Trim(),
            NormalizedName = normalized,
            Code = string.IsNullOrWhiteSpace(code) ? $"custom_{Guid.NewGuid():N}"[..16] : code,
            Description = dto.Description?.Trim(),
            Icon = string.IsNullOrWhiteSpace(dto.Icon) ? "payments" : dto.Icon.Trim(),
            RequiresReference = dto.RequiresReference,
            IsActive = dto.IsActive,
            IsSystemDefault = false,
            SortOrder = dto.SortOrder > 0 ? dto.SortOrder : maxSort + 1,
            CreatedAt = DateTime.UtcNow
        };

        await _methodRepo.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "ExpensePaymentMethod", entity.Id, ExpenseAuditActions.Created,
            $"Created payment method '{entity.Name}'", actor, new { entity.Name, entity.Code, entity.RequiresReference }, cancellationToken);

        return (await GetByIdAsync(entity.Id, cancellationToken))!;
    }

    public async Task<ExpensePaymentMethodDto?> UpdateAsync(
        Guid id,
        SaveExpensePaymentMethodDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var entity = await _methodRepo.Query()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == id, cancellationToken);
        if (entity == null) return null;

        var normalized = dto.Name.Trim().ToLowerInvariant();
        var duplicate = await _methodRepo.Query().AsNoTracking()
            .AnyAsync(m => m.TenantId == tenantId && m.Id != id && m.NormalizedName == normalized, cancellationToken);
        if (duplicate)
            throw new InvalidOperationException($"Another payment method named '{dto.Name.Trim()}' already exists.");

        var before = new { entity.Name, entity.Code, entity.Description, entity.Icon, entity.RequiresReference, entity.IsActive };

        entity.Name = dto.Name.Trim();
        entity.NormalizedName = normalized;
        if (!string.IsNullOrWhiteSpace(dto.Code)) entity.Code = dto.Code.Trim().ToLowerInvariant();
        entity.Description = dto.Description?.Trim();
        entity.Icon = string.IsNullOrWhiteSpace(dto.Icon) ? entity.Icon : dto.Icon.Trim();
        entity.RequiresReference = dto.RequiresReference;
        entity.IsActive = dto.IsActive;
        if (dto.SortOrder > 0) entity.SortOrder = dto.SortOrder;
        entity.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "ExpensePaymentMethod", entity.Id, ExpenseAuditActions.Updated,
            $"Updated payment method '{entity.Name}'", actor,
            new { before, after = new { entity.Name, entity.Code, entity.Description, entity.Icon, entity.RequiresReference, entity.IsActive } },
            cancellationToken);

        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    public async Task<ExpensePaymentMethodDto?> ToggleActiveAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var entity = await _methodRepo.Query()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == id, cancellationToken);
        if (entity == null) return null;

        entity.IsActive = !entity.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var action = entity.IsActive ? ExpenseAuditActions.Activated : ExpenseAuditActions.Deactivated;
        await _audit.LogAsync(tenantId, "ExpensePaymentMethod", entity.Id, action,
            $"{action} payment method '{entity.Name}'", actor, new { entity.IsActive }, cancellationToken);

        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var entity = await _methodRepo.Query()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == id, cancellationToken);
        if (entity == null) return false;

        var usedInExpenses = await _expenseRepo.Query().AsNoTracking()
            .AnyAsync(e => e.TenantId == tenantId && e.PaymentMethodId == id, cancellationToken);
        var usedInRecurring = await _recurringRepo.Query().AsNoTracking()
            .AnyAsync(r => r.TenantId == tenantId && r.PaymentMethodId == id, cancellationToken);

        if (usedInExpenses || usedInRecurring)
        {
            throw new InvalidOperationException(
                $"Cannot delete payment method '{entity.Name}' because it is referenced by existing records. Deactivate it instead.");
        }

        await _methodRepo.SoftDeleteAsync(entity.Id, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "ExpensePaymentMethod", entity.Id, ExpenseAuditActions.Deleted,
            $"Archived payment method '{entity.Name}'", actor, new { entity.Name }, cancellationToken);

        return true;
    }

    private Guid RequireTenantId()
    {
        if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant context is required.");
        return _currentTenant.TenantId.Value;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphaNumRegex();
}

