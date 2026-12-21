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

public class ExpenseSettingsService : IExpenseSettingsService
{
    private readonly IExpenseRepository<ExpenseSettings> _settingsRepo;
    private readonly IExpenseDefaultSeederService _seeder;
    private readonly IExpenseAuditService _audit;
    private readonly IExpenseUnitOfWork _unitOfWork;
    private readonly ICurrentTenant _currentTenant;
    private readonly UpdateExpenseSettingsValidator _validator = new();

    public ExpenseSettingsService(
        IExpenseRepository<ExpenseSettings> settingsRepo,
        IExpenseDefaultSeederService seeder,
        IExpenseAuditService audit,
        IExpenseUnitOfWork unitOfWork,
        ICurrentTenant currentTenant)
    {
        _settingsRepo = settingsRepo;
        _seeder = seeder;
        _audit = audit;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
    }

    public async Task<ExpenseSettingsDto> GetSettingsAsync(
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        await _seeder.EnsureTenantDefaultsAsync(tenantId, cancellationToken);

        var settings = await _settingsRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.OwnerUserId == ownerUserId, cancellationToken);

        if (settings == null)
        {
            settings = new ExpenseSettings
            {
                TenantId = tenantId,
                OwnerUserId = ownerUserId,
                CurrencyCode = "ETB",
                DefaultWarningThresholdPercent = 75m,
                DefaultCriticalThresholdPercent = 90m,
                AutoGenerateRecurringEnabled = true,
                DefaultRecurringCatchUpMissed = false,
                RequireCategory = false,
                RequirePaymentMethod = false,
                MaxAttachmentSizeMb = 10,
                FiscalYearStartMonth = 1,
                UpdatedByUserId = ownerUserId,
                UpdatedAt = DateTime.UtcNow
            };
            await _settingsRepo.AddAsync(settings, cancellationToken);
            try { await _unitOfWork.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException) { }
        }

        return Map(settings);
    }

    public async Task<ExpenseSettingsDto> UpdateSettingsAsync(
        UpdateExpenseSettingsDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        await _seeder.EnsureTenantDefaultsAsync(tenantId, cancellationToken);

        var settings = await _settingsRepo.Query()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.OwnerUserId == ownerUserId, cancellationToken);

        if (settings == null)
        {
            settings = new ExpenseSettings { TenantId = tenantId, OwnerUserId = ownerUserId };
            await _settingsRepo.AddAsync(settings, cancellationToken);
        }

        var before = Map(settings);

        settings.CurrencyCode = dto.CurrencyCode.Trim().ToUpperInvariant();
        settings.DefaultWarningThresholdPercent = decimal.Round(dto.DefaultWarningThresholdPercent, 2);
        settings.DefaultCriticalThresholdPercent = decimal.Round(dto.DefaultCriticalThresholdPercent, 2);
        settings.AutoGenerateRecurringEnabled = dto.AutoGenerateRecurringEnabled;
        settings.DefaultRecurringCatchUpMissed = dto.DefaultRecurringCatchUpMissed;
        settings.RequireCategory = dto.RequireCategory;
        settings.RequirePaymentMethod = dto.RequirePaymentMethod;
        settings.RequireReceiptAboveAmount = dto.RequireReceiptAboveAmount.HasValue
            ? decimal.Round(dto.RequireReceiptAboveAmount.Value, 2)
            : null;
        settings.MaxAttachmentSizeMb = dto.MaxAttachmentSizeMb;
        settings.FiscalYearStartMonth = dto.FiscalYearStartMonth;
        settings.UpdatedByUserId = ownerUserId;
        settings.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var after = Map(settings);
        await _audit.LogAsync(tenantId, ownerUserId, "ExpenseSettings", settings.Id, ExpenseAuditActions.Updated,
            "Updated personal expense module settings", actor, new { before, after }, cancellationToken);

        return after;
    }

    private Guid RequireTenantId()
    {
        if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant context is required.");
        return _currentTenant.TenantId.Value;
    }

    private static ExpenseSettingsDto Map(ExpenseSettings s) => new()
    {
        Id = s.Id,
        CurrencyCode = s.CurrencyCode,
        DefaultWarningThresholdPercent = s.DefaultWarningThresholdPercent,
        DefaultCriticalThresholdPercent = s.DefaultCriticalThresholdPercent,
        AutoGenerateRecurringEnabled = s.AutoGenerateRecurringEnabled,
        DefaultRecurringCatchUpMissed = s.DefaultRecurringCatchUpMissed,
        RequireCategory = s.RequireCategory,
        RequirePaymentMethod = s.RequirePaymentMethod,
        RequireReceiptAboveAmount = s.RequireReceiptAboveAmount,
        MaxAttachmentSizeMb = s.MaxAttachmentSizeMb,
        FiscalYearStartMonth = s.FiscalYearStartMonth,
        UpdatedAt = s.UpdatedAt
    };
}
