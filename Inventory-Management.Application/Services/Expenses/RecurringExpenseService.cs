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

public class RecurringExpenseService : IRecurringExpenseService
{
    private const int MaxCatchUpOccurrencesPerRun = 12;

    private readonly IExpenseRepository<RecurringExpense> _recurringRepo;
    private readonly IExpenseRepository<Expense> _expenseRepo;
    private readonly IExpenseRepository<ExpenseCategory> _categoryRepo;
    private readonly IExpenseRepository<ExpensePaymentMethod> _methodRepo;
    private readonly IExpenseAuditService _audit;
    private readonly IExpenseUnitOfWork _unitOfWork;
    private readonly ICurrentTenant _currentTenant;
    private readonly SaveRecurringExpenseValidator _validator = new();

    public RecurringExpenseService(
        IExpenseRepository<RecurringExpense> recurringRepo,
        IExpenseRepository<Expense> expenseRepo,
        IExpenseRepository<ExpenseCategory> categoryRepo,
        IExpenseRepository<ExpensePaymentMethod> methodRepo,
        IExpenseAuditService audit,
        IExpenseUnitOfWork unitOfWork,
        ICurrentTenant currentTenant)
    {
        _recurringRepo = recurringRepo;
        _expenseRepo = expenseRepo;
        _categoryRepo = categoryRepo;
        _methodRepo = methodRepo;
        _audit = audit;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
    }

    public async Task<PagedExpenseResult<RecurringExpenseDto>> GetPagedAsync(
        RecurringExpenseStatus? status,
        Guid? categoryId,
        RecurrenceFrequency? frequency,
        string? search,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var query = _recurringRepo.Query().AsNoTracking()
            .Include(r => r.Category)
            .Include(r => r.PaymentMethod)
            .Where(r => r.TenantId == tenantId);

        if (status.HasValue)
            query = query.Where(r => r.Status == status.Value);
        if (categoryId.HasValue)
            query = query.Where(r => r.CategoryId == categoryId.Value);
        if (frequency.HasValue)
            query = query.Where(r => r.Frequency == frequency.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(r =>
                r.Title.ToLower().Contains(term) ||
                (r.VendorName != null && r.VendorName.ToLower().Contains(term)) ||
                (r.PaidTo != null && r.PaidTo.ToLower().Contains(term)));
        }

        var total = await query.CountAsync(cancellationToken);
        var totalExpected = await query
            .Where(r => r.Status == RecurringExpenseStatus.Active)
            .SumAsync(r => (decimal?)r.ExpectedAmount, cancellationToken) ?? 0m;

        var safePage = Math.Max(1, page);
        var safeSize = Math.Clamp(pageSize, 1, 100);
        var items = await query
            .OrderBy(r => r.Status)
            .ThenBy(r => r.NextDueDate)
            .Skip((safePage - 1) * safeSize)
            .Take(safeSize)
            .ToListAsync(cancellationToken);

        var ids = items.Select(i => i.Id).ToList();
        var counts = await _expenseRepo.Query().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.RecurringExpenseId != null && ids.Contains(e.RecurringExpenseId.Value))
            .GroupBy(e => e.RecurringExpenseId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, cancellationToken);

        var today = ExpenseDateRangeHelper.StartOfDay(DateTime.UtcNow);
        return new PagedExpenseResult<RecurringExpenseDto>
        {
            Items = items.Select(r => Map(r, counts.GetValueOrDefault(r.Id), today)).ToList(),
            TotalCount = total,
            Page = safePage,
            PageSize = safeSize,
            TotalAmount = decimal.Round(totalExpected, 2)
        };
    }

    public async Task<RecurringExpenseDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var entity = await _recurringRepo.Query().AsNoTracking()
            .Include(r => r.Category)
            .Include(r => r.PaymentMethod)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, cancellationToken);
        if (entity == null) return null;

        var count = await _expenseRepo.Query().AsNoTracking()
            .CountAsync(e => e.TenantId == tenantId && e.RecurringExpenseId == id, cancellationToken);

        return Map(entity, count, ExpenseDateRangeHelper.StartOfDay(DateTime.UtcNow));
    }

    public async Task<RecurringExpenseDto> CreateAsync(
        SaveRecurringExpenseDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var cleanKey = string.IsNullOrWhiteSpace(dto.IdempotencyKey) ? null : dto.IdempotencyKey.Trim();
        if (cleanKey != null)
        {
            var existing = await _recurringRepo.Query().AsNoTracking()
                .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.IdempotencyKey == cleanKey, cancellationToken);
            if (existing != null)
                return (await GetByIdAsync(existing.Id, cancellationToken))!;
        }

        await ValidateReferencesAsync(tenantId, dto.CategoryId, dto.PaymentMethodId, cancellationToken);

        var startDate = ExpenseDateRangeHelper.StartOfDay(dto.StartDate);
        var nextDue = dto.NextDueDate.HasValue ? ExpenseDateRangeHelper.StartOfDay(dto.NextDueDate.Value) : startDate;
        var endDate = dto.EndDate.HasValue ? ExpenseDateRangeHelper.StartOfDay(dto.EndDate.Value) : (DateTime?)null;

        var entity = new RecurringExpense
        {
            TenantId = tenantId,
            Title = dto.Title.Trim(),
            Description = dto.Description?.Trim(),
            CategoryId = dto.CategoryId,
            PaymentMethodId = dto.PaymentMethodId,
            ExpectedAmount = decimal.Round(dto.ExpectedAmount, 2, MidpointRounding.AwayFromZero),
            PaidTo = dto.PaidTo?.Trim(),
            VendorName = dto.VendorName?.Trim(),
            Notes = dto.Notes?.Trim(),
            Frequency = dto.Frequency,
            IntervalCount = Math.Max(1, dto.IntervalCount),
            CustomIntervalDays = dto.Frequency == RecurrenceFrequency.Custom ? dto.CustomIntervalDays : null,
            StartDate = startDate,
            NextDueDate = nextDue,
            EndDate = endDate,
            Status = RecurringExpenseStatus.Active,
            AutoGenerate = dto.AutoGenerate,
            AutoMarkPaid = dto.AutoMarkPaid,
            CatchUpMissedPeriods = dto.CatchUpMissedPeriods,
            IdempotencyKey = cleanKey,
            CreatedByUserId = actor.UserId,
            CreatedByName = actor.DisplayName,
            CreatedAt = DateTime.UtcNow
        };

        await _recurringRepo.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "RecurringExpense", entity.Id, ExpenseAuditActions.Created,
            $"Created recurring expense '{entity.Title}' ({entity.Frequency}, {entity.ExpectedAmount:N2})", actor,
            new { entity.Title, entity.ExpectedAmount, entity.Frequency, entity.StartDate, entity.NextDueDate, entity.AutoMarkPaid },
            cancellationToken);

        return (await GetByIdAsync(entity.Id, cancellationToken))!;
    }

    public async Task<RecurringExpenseDto?> UpdateAsync(
        Guid id,
        SaveRecurringExpenseDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var entity = await _recurringRepo.Query()
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, cancellationToken);
        if (entity == null) return null;

        await ValidateReferencesAsync(tenantId, dto.CategoryId, dto.PaymentMethodId, cancellationToken);

        entity.Title = dto.Title.Trim();
        entity.Description = dto.Description?.Trim();
        entity.CategoryId = dto.CategoryId;
        entity.PaymentMethodId = dto.PaymentMethodId;
        entity.ExpectedAmount = decimal.Round(dto.ExpectedAmount, 2, MidpointRounding.AwayFromZero);
        entity.PaidTo = dto.PaidTo?.Trim();
        entity.VendorName = dto.VendorName?.Trim();
        entity.Notes = dto.Notes?.Trim();
        entity.Frequency = dto.Frequency;
        entity.IntervalCount = Math.Max(1, dto.IntervalCount);
        entity.CustomIntervalDays = dto.Frequency == RecurrenceFrequency.Custom ? dto.CustomIntervalDays : null;
        entity.StartDate = ExpenseDateRangeHelper.StartOfDay(dto.StartDate);
        if (dto.NextDueDate.HasValue)
            entity.NextDueDate = ExpenseDateRangeHelper.StartOfDay(dto.NextDueDate.Value);
        entity.EndDate = dto.EndDate.HasValue ? ExpenseDateRangeHelper.StartOfDay(dto.EndDate.Value) : null;
        entity.AutoGenerate = dto.AutoGenerate;
        entity.AutoMarkPaid = dto.AutoMarkPaid;
        entity.CatchUpMissedPeriods = dto.CatchUpMissedPeriods;
        entity.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "RecurringExpense", entity.Id, ExpenseAuditActions.Updated,
            $"Updated recurring expense '{entity.Title}'", actor,
            new { entity.ExpectedAmount, entity.Frequency, entity.NextDueDate, entity.EndDate }, cancellationToken);

        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var entity = await _recurringRepo.Query()
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, cancellationToken);
        if (entity == null) return false;

        await _recurringRepo.SoftDeleteAsync(entity.Id, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "RecurringExpense", entity.Id, ExpenseAuditActions.Deleted,
            $"Deleted recurring expense template '{entity.Title}'", actor, null, cancellationToken);

        return true;
    }

    public Task<RecurringExpenseDto?> PauseAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default)
        => ChangeStatusAsync(id, RecurringExpenseStatus.Paused, ExpenseAuditActions.Paused, actor, cancellationToken);

    public Task<RecurringExpenseDto?> ResumeAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default)
        => ChangeStatusAsync(id, RecurringExpenseStatus.Active, ExpenseAuditActions.Resumed, actor, cancellationToken);

    public Task<RecurringExpenseDto?> TerminateAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default)
        => ChangeStatusAsync(id, RecurringExpenseStatus.Terminated, ExpenseAuditActions.Terminated, actor, cancellationToken);

    public async Task<RecurringGenerationResultDto> GenerateForTemplateAsync(
        Guid id,
        DateTime? upToDateUtc,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var template = await _recurringRepo.Query()
            .Include(r => r.Category)
            .Include(r => r.PaymentMethod)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Recurring expense template not found.");

        if (template.Status != RecurringExpenseStatus.Active)
            throw new InvalidOperationException($"Cannot generate expenses for a {template.Status} recurring template.");

        var targetDate = ExpenseDateRangeHelper.StartOfDay(upToDateUtc ?? DateTime.UtcNow);
        return await ProcessSingleTemplateAsync(tenantId, template, targetDate, forceManualSingleIfFuture: true, actor, cancellationToken);
    }

    public async Task<RecurringGenerationResultDto> ProcessDueForTenantAsync(
        Guid tenantId,
        DateTime? asOfDateUtc = null,
        ExpenseAuthorizationHelper.ExpenseUserContext? actor = null,
        CancellationToken cancellationToken = default)
    {
        var asOf = ExpenseDateRangeHelper.StartOfDay(asOfDateUtc ?? DateTime.UtcNow);
        var templates = await _recurringRepo.Query()
            .IgnoreQueryFilters()
            .Include(r => r.Category)
            .Include(r => r.PaymentMethod)
            .Where(r => r.TenantId == tenantId && !r.IsDeleted && r.Status == RecurringExpenseStatus.Active && r.AutoGenerate && r.NextDueDate <= asOf)
            .ToListAsync(cancellationToken);

        var total = new RecurringGenerationResultDto();
        foreach (var template in templates)
        {
            var res = await ProcessSingleTemplateAsync(tenantId, template, asOf, forceManualSingleIfFuture: false, actor, cancellationToken);
            total.ProcessedTemplates += res.ProcessedTemplates;
            total.GeneratedExpensesCount += res.GeneratedExpensesCount;
            total.SkippedDuplicatesCount += res.SkippedDuplicatesCount;
            total.SkippedMissedPeriodsCount += res.SkippedMissedPeriodsCount;
            total.GeneratedExpenses.AddRange(res.GeneratedExpenses);
        }

        return total;
    }

    private async Task<RecurringGenerationResultDto> ProcessSingleTemplateAsync(
        Guid tenantId,
        RecurringExpense template,
        DateTime asOfDate,
        bool forceManualSingleIfFuture,
        ExpenseAuthorizationHelper.ExpenseUserContext? actor,
        CancellationToken cancellationToken)
    {
        var result = new RecurringGenerationResultDto { ProcessedTemplates = 1 };
        var anchorDay = template.StartDate.Day;

        if (template.NextDueDate > asOfDate && !forceManualSingleIfFuture)
            return result;

        var dueDatesToProcess = new List<DateTime>();
        var cursor = ExpenseDateRangeHelper.StartOfDay(template.NextDueDate);

        if (cursor > asOfDate && forceManualSingleIfFuture)
        {
            dueDatesToProcess.Add(cursor);
            cursor = ExpenseDateRangeHelper.AdvanceRecurrenceDate(cursor, template.Frequency, template.IntervalCount, template.CustomIntervalDays, anchorDay);
        }
        else if (!template.CatchUpMissedPeriods)
        {
            // Safe missed period handling: skip stale past periods, only generate the most recent due period <= asOfDate.
            DateTime? latestDue = null;
            int safety = 0;
            while (cursor <= asOfDate && safety < 500)
            {
                if (template.EndDate.HasValue && cursor > ExpenseDateRangeHelper.StartOfDay(template.EndDate.Value))
                    break;
                if (latestDue.HasValue) result.SkippedMissedPeriodsCount++;
                latestDue = cursor;
                cursor = ExpenseDateRangeHelper.AdvanceRecurrenceDate(cursor, template.Frequency, template.IntervalCount, template.CustomIntervalDays, anchorDay);
                safety++;
            }
            if (latestDue.HasValue)
                dueDatesToProcess.Add(latestDue.Value);
        }
        else
        {
            int generatedOrQueued = 0;
            while (cursor <= asOfDate && generatedOrQueued < MaxCatchUpOccurrencesPerRun)
            {
                if (template.EndDate.HasValue && cursor > ExpenseDateRangeHelper.StartOfDay(template.EndDate.Value))
                    break;
                dueDatesToProcess.Add(cursor);
                cursor = ExpenseDateRangeHelper.AdvanceRecurrenceDate(cursor, template.Frequency, template.IntervalCount, template.CustomIntervalDays, anchorDay);
                generatedOrQueued++;
            }
        }

        foreach (var dueDate in dueDatesToProcess)
        {
            var periodKey = $"{dueDate:yyyy-MM-dd}";
            var alreadyExists = await _expenseRepo.Query()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(e => e.TenantId == tenantId
                               && e.RecurringExpenseId == template.Id
                               && e.RecurringPeriodKey == periodKey,
                    cancellationToken);

            if (alreadyExists)
            {
                result.SkippedDuplicatesCount++;
                continue;
            }

            var status = template.AutoMarkPaid ? ExpenseStatus.Paid : ExpenseStatus.Unpaid;
            var expense = new Expense
            {
                TenantId = tenantId,
                Title = template.Title,
                Description = template.Description,
                CategoryId = template.CategoryId,
                PaymentMethodId = template.PaymentMethodId,
                Amount = template.ExpectedAmount,
                ExpenseDate = dueDate,
                PaidTo = template.PaidTo,
                VendorName = template.VendorName,
                Notes = template.Notes ?? $"Generated from recurring template ({template.Frequency}) for {periodKey}.",
                Status = status,
                PaidAt = status == ExpenseStatus.Paid ? dueDate : null,
                RecurringExpenseId = template.Id,
                RecurringPeriodKey = periodKey,
                IdempotencyKey = $"recurring:{template.Id:N}:{periodKey}",
                CreatedByUserId = actor?.UserId ?? template.CreatedByUserId ?? "system",
                CreatedByName = actor?.DisplayName ?? "Recurring Scheduler",
                CreatedAt = DateTime.UtcNow
            };

            try
            {
                await _unitOfWork.ExecuteInTransactionAsync(async ct =>
                {
                    await _expenseRepo.AddAsync(expense, ct);
                    await _unitOfWork.SaveChangesAsync(ct);

                    await _audit.LogAsync(tenantId, "Expense", expense.Id, ExpenseAuditActions.Generated,
                        $"Generated {(status == ExpenseStatus.Paid ? "paid" : "unpaid due")} expense '{expense.Title}' for period {periodKey}",
                        actor, new { template.Id, periodKey, expense.Amount, Status = status.ToString() }, ct);
                }, cancellationToken);

                template.LastGeneratedDate = dueDate;
                template.LastGeneratedPeriodKey = periodKey;
                result.GeneratedExpensesCount++;
                result.GeneratedExpenses.Add(ExpenseService.MapExpense(expense));
            }
            catch (DbUpdateException)
            {
                // Unique index (TenantId, RecurringExpenseId, RecurringPeriodKey) prevented a concurrent duplicate.
                result.SkippedDuplicatesCount++;
            }
        }

        template.NextDueDate = cursor;
        template.UpdatedAt = DateTime.UtcNow;

        if (template.EndDate.HasValue && template.NextDueDate > ExpenseDateRangeHelper.StartOfDay(template.EndDate.Value))
        {
            template.Status = RecurringExpenseStatus.Completed;
            await _audit.LogAsync(tenantId, "RecurringExpense", template.Id, ExpenseAuditActions.Completed,
                $"Recurring expense '{template.Title}' reached its end date and completed.", actor, null, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }

    private async Task<RecurringExpenseDto?> ChangeStatusAsync(
        Guid id,
        RecurringExpenseStatus newStatus,
        string auditAction,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken)
    {
        var tenantId = RequireTenantId();
        var entity = await _recurringRepo.Query()
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, cancellationToken);
        if (entity == null) return null;

        if (entity.Status == RecurringExpenseStatus.Terminated && newStatus == RecurringExpenseStatus.Active)
            throw new InvalidOperationException("A terminated recurring expense cannot be resumed. Create a new template instead.");

        entity.Status = newStatus;
        entity.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, "RecurringExpense", entity.Id, auditAction,
            $"{auditAction} recurring expense '{entity.Title}'", actor, new { Status = newStatus.ToString() }, cancellationToken);

        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    private async Task ValidateReferencesAsync(Guid tenantId, Guid? categoryId, Guid? paymentMethodId, CancellationToken ct)
    {
        if (categoryId.HasValue)
        {
            var exists = await _categoryRepo.Query().AsNoTracking().AnyAsync(c => c.TenantId == tenantId && c.Id == categoryId.Value, ct);
            if (!exists) throw new ArgumentException("Selected expense category was not found.");
        }
        if (paymentMethodId.HasValue)
        {
            var exists = await _methodRepo.Query().AsNoTracking().AnyAsync(m => m.TenantId == tenantId && m.Id == paymentMethodId.Value, ct);
            if (!exists) throw new ArgumentException("Selected payment method was not found.");
        }
    }

    private Guid RequireTenantId()
    {
        if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant context is required.");
        return _currentTenant.TenantId.Value;
    }

    private static RecurringExpenseDto Map(RecurringExpense r, int generatedCount, DateTime todayUtc)
    {
        var missed = 0;
        if (r.Status == RecurringExpenseStatus.Active && r.NextDueDate < todayUtc)
        {
            var cursor = ExpenseDateRangeHelper.StartOfDay(r.NextDueDate);
            var anchor = r.StartDate.Day;
            while (cursor < todayUtc && missed < 99)
            {
                if (r.EndDate.HasValue && cursor > ExpenseDateRangeHelper.StartOfDay(r.EndDate.Value))
                    break;
                missed++;
                cursor = ExpenseDateRangeHelper.AdvanceRecurrenceDate(cursor, r.Frequency, r.IntervalCount, r.CustomIntervalDays, anchor);
            }
        }

        return new RecurringExpenseDto
        {
            Id = r.Id,
            Title = r.Title,
            Description = r.Description,
            CategoryId = r.CategoryId,
            CategoryName = r.Category?.Name,
            CategoryIcon = r.Category?.Icon,
            CategoryColor = r.Category?.Color,
            PaymentMethodId = r.PaymentMethodId,
            PaymentMethodName = r.PaymentMethod?.Name,
            ExpectedAmount = decimal.Round(r.ExpectedAmount, 2),
            PaidTo = r.PaidTo,
            VendorName = r.VendorName,
            Notes = r.Notes,
            Frequency = r.Frequency,
            IntervalCount = r.IntervalCount,
            CustomIntervalDays = r.CustomIntervalDays,
            StartDate = r.StartDate,
            NextDueDate = r.NextDueDate,
            EndDate = r.EndDate,
            LastGeneratedDate = r.LastGeneratedDate,
            LastGeneratedPeriodKey = r.LastGeneratedPeriodKey,
            Status = r.Status,
            AutoGenerate = r.AutoGenerate,
            AutoMarkPaid = r.AutoMarkPaid,
            CatchUpMissedPeriods = r.CatchUpMissedPeriods,
            GeneratedExpenseCount = generatedCount,
            MissedPeriodsCount = missed,
            CreatedByName = r.CreatedByName,
            CreatedAt = r.CreatedAt,
            UpdatedAt = r.UpdatedAt
        };
    }
}

