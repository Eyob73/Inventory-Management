using FluentValidation;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Repositories.Expenses;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Application.Validators.Expenses;
using Inventory_Management.Domain.Entities.Expenses;
using Inventory_Management.Domain.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services.Expenses;

public class ExpenseService : IExpenseService
{
    private readonly IExpenseRepository<Expense> _expenseRepo;
    private readonly IExpenseRepository<ExpenseCategory> _categoryRepo;
    private readonly IExpenseRepository<ExpensePaymentMethod> _methodRepo;
    private readonly IExpenseRepository<ExpenseAttachment> _attachmentRepo;
    private readonly IExpenseRepository<RecurringExpense> _recurringRepo;
    private readonly IExpenseRepository<ExpenseSettings> _settingsRepo;
    private readonly IExpenseAttachmentStorageService _storage;
    private readonly IExpenseDefaultSeederService _seeder;
    private readonly IExpenseBudgetService _budgetService;
    private readonly IExpenseAuditService _audit;
    private readonly IExpenseUnitOfWork _unitOfWork;
    private readonly ICurrentTenant _currentTenant;
    private readonly CreateExpenseValidator _createValidator = new();
    private readonly UpdateExpenseValidator _updateValidator = new();

    public ExpenseService(
        IExpenseRepository<Expense> expenseRepo,
        IExpenseRepository<ExpenseCategory> categoryRepo,
        IExpenseRepository<ExpensePaymentMethod> methodRepo,
        IExpenseRepository<ExpenseAttachment> attachmentRepo,
        IExpenseRepository<RecurringExpense> recurringRepo,
        IExpenseRepository<ExpenseSettings> settingsRepo,
        IExpenseAttachmentStorageService storage,
        IExpenseDefaultSeederService seeder,
        IExpenseBudgetService budgetService,
        IExpenseAuditService audit,
        IExpenseUnitOfWork unitOfWork,
        ICurrentTenant currentTenant)
    {
        _expenseRepo = expenseRepo;
        _categoryRepo = categoryRepo;
        _methodRepo = methodRepo;
        _attachmentRepo = attachmentRepo;
        _recurringRepo = recurringRepo;
        _settingsRepo = settingsRepo;
        _storage = storage;
        _seeder = seeder;
        _budgetService = budgetService;
        _audit = audit;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
    }

    public async Task<PagedExpenseResult<ExpenseDto>> GetPagedAsync(
        ExpenseQueryDto query,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var (startUtc, endUtc) = ExpenseDateRangeHelper.ResolveRange(query.DateRange, query.StartDate, query.EndDate);

        // STRICT (TenantId, OwnerUserId) isolation — applies to EVERY role including Admin & Manager
        var q = _expenseRepo.Query().AsNoTracking()
            .Include(e => e.Category)
            .Include(e => e.PaymentMethod)
            .Include(e => e.RecurringExpense)
            .Include(e => e.Attachments)
            .Where(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(e =>
                e.Title.ToLower().Contains(term) ||
                (e.Description != null && e.Description.ToLower().Contains(term)) ||
                (e.VendorName != null && e.VendorName.ToLower().Contains(term)) ||
                (e.PaidTo != null && e.PaidTo.ToLower().Contains(term)) ||
                (e.PaymentReference != null && e.PaymentReference.ToLower().Contains(term)) ||
                (e.Notes != null && e.Notes.ToLower().Contains(term)));
        }

        if (query.CategoryId.HasValue)
            q = q.Where(e => e.CategoryId == query.CategoryId.Value);
        if (query.PaymentMethodId.HasValue)
            q = q.Where(e => e.PaymentMethodId == query.PaymentMethodId.Value);
        if (query.Status.HasValue)
            q = q.Where(e => e.Status == query.Status.Value);
        if (query.RecurringExpenseId.HasValue)
            q = q.Where(e => e.RecurringExpenseId == query.RecurringExpenseId.Value);
        if (!string.IsNullOrWhiteSpace(query.VendorName))
        {
            var v = query.VendorName.Trim().ToLowerInvariant();
            q = q.Where(e => e.VendorName != null && e.VendorName.ToLower().Contains(v));
        }
        if (startUtc.HasValue)
            q = q.Where(e => e.ExpenseDate >= startUtc.Value);
        if (endUtc.HasValue)
            q = q.Where(e => e.ExpenseDate <= endUtc.Value);
        if (query.MinAmount.HasValue)
            q = q.Where(e => e.Amount >= query.MinAmount.Value);
        if (query.MaxAmount.HasValue)
            q = q.Where(e => e.Amount <= query.MaxAmount.Value);

        var totalCount = await q.CountAsync(cancellationToken);
        var totalAmount = await q.Where(e => e.Status == ExpenseStatus.Paid)
            .SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        var sortKey = (query.SortBy ?? "expenseDate").Trim().ToLowerInvariant();
        q = (sortKey, query.Descending) switch
        {
            ("title", true) => q.OrderByDescending(e => e.Title),
            ("title", false) => q.OrderBy(e => e.Title),
            ("amount", true) => q.OrderByDescending(e => e.Amount),
            ("amount", false) => q.OrderBy(e => e.Amount),
            ("category", true) => q.OrderByDescending(e => e.Category != null ? e.Category.Name : ""),
            ("category", false) => q.OrderBy(e => e.Category != null ? e.Category.Name : ""),
            ("status", true) => q.OrderByDescending(e => e.Status),
            ("status", false) => q.OrderBy(e => e.Status),
            ("createdat", true) => q.OrderByDescending(e => e.CreatedAt),
            ("createdat", false) => q.OrderBy(e => e.CreatedAt),
            (_, false) => q.OrderBy(e => e.ExpenseDate).ThenBy(e => e.CreatedAt),
            _ => q.OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.CreatedAt)
        };

        var safePage = Math.Max(1, query.Page);
        var safeSize = Math.Clamp(query.PageSize, 1, 100);
        var entities = await q
            .Skip((safePage - 1) * safeSize)
            .Take(safeSize)
            .ToListAsync(cancellationToken);

        return new PagedExpenseResult<ExpenseDto>
        {
            Items = entities.Select(MapExpense).ToList(),
            TotalCount = totalCount,
            Page = safePage,
            PageSize = safeSize,
            TotalAmount = decimal.Round(totalAmount, 2)
        };
    }

    public async Task<ExpenseDto?> GetByIdAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var entity = await _expenseRepo.Query().AsNoTracking()
            .Include(e => e.Category)
            .Include(e => e.PaymentMethod)
            .Include(e => e.RecurringExpense)
            .Include(e => e.Attachments)
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.Id == id, cancellationToken);

        return entity == null ? null : MapExpense(entity);
    }

    public async Task<ExpenseDto> CreateAsync(
        CreateExpenseDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _createValidator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        await _seeder.EnsureTenantDefaultsAsync(tenantId, cancellationToken);

        var cleanKey = string.IsNullOrWhiteSpace(dto.IdempotencyKey) ? null : dto.IdempotencyKey.Trim();
        if (cleanKey != null)
        {
            var existing = await _expenseRepo.Query().AsNoTracking()
                .Include(e => e.Category)
                .Include(e => e.PaymentMethod)
                .Include(e => e.RecurringExpense)
                .Include(e => e.Attachments)
                .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.IdempotencyKey == cleanKey, cancellationToken);
            if (existing != null)
                return MapExpense(existing);
        }

        var settings = await _settingsRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.OwnerUserId == ownerUserId, cancellationToken);

        if (settings?.RequireCategory == true && !dto.CategoryId.HasValue)
            throw new ArgumentException("An expense category is required by your settings.");
        if (settings?.RequirePaymentMethod == true && !dto.PaymentMethodId.HasValue)
            throw new ArgumentException("A payment method is required by your settings.");

        await ValidateReferencesAsync(tenantId, ownerUserId, dto.CategoryId, dto.PaymentMethodId, cancellationToken);

        var expenseDate = NormalizeUtc(dto.ExpenseDate);
        var now = DateTime.UtcNow;

        // OwnerUserId is ALWAYS derived from server-side authenticated claims — never from client payloads!
        var entity = new Expense
        {
            TenantId = tenantId,
            OwnerUserId = ownerUserId,
            Title = dto.Title.Trim(),
            Description = dto.Description?.Trim(),
            CategoryId = dto.CategoryId,
            Amount = decimal.Round(dto.Amount, 2, MidpointRounding.AwayFromZero),
            ExpenseDate = expenseDate,
            PaymentMethodId = dto.PaymentMethodId,
            PaymentReference = dto.PaymentReference?.Trim(),
            PaidTo = dto.PaidTo?.Trim(),
            VendorName = dto.VendorName?.Trim(),
            Notes = dto.Notes?.Trim(),
            Status = dto.Status,
            PaidAt = dto.Status == ExpenseStatus.Paid ? expenseDate : null,
            IdempotencyKey = cleanKey,
            CreatedByUserId = ownerUserId,
            CreatedByName = actor.DisplayName,
            CreatedAt = now
        };

        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await _expenseRepo.AddAsync(entity, ct);
                await _unitOfWork.SaveChangesAsync(ct);

                await _audit.LogAsync(tenantId, ownerUserId, "Expense", entity.Id, ExpenseAuditActions.Created,
                    $"Recorded expense '{entity.Title}' for {entity.Amount:N2}", actor,
                    new
                    {
                        entity.Title,
                        entity.Amount,
                        entity.ExpenseDate,
                        entity.CategoryId,
                        entity.PaymentMethodId,
                        entity.Status
                    }, ct);
            }, cancellationToken);
        }
        catch (DbUpdateException) when (cleanKey != null)
        {
            var existing = await _expenseRepo.Query().AsNoTracking()
                .Include(e => e.Category)
                .Include(e => e.PaymentMethod)
                .Include(e => e.RecurringExpense)
                .Include(e => e.Attachments)
                .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.IdempotencyKey == cleanKey, cancellationToken);
            if (existing != null)
                return MapExpense(existing);
            throw;
        }

        return (await GetByIdAsync(entity.Id, actor, cancellationToken))!;
    }

    public async Task<ExpenseDto?> UpdateAsync(
        Guid id,
        UpdateExpenseDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var validation = await _updateValidator.ValidateAsync(dto, cancellationToken);
        if (!validation.IsValid)
            throw new ValidationException(validation.Errors);

        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var entity = await _expenseRepo.Query()
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.Id == id, cancellationToken);
        if (entity == null) return null;

        var settings = await _settingsRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.OwnerUserId == ownerUserId, cancellationToken);
        if (settings?.RequireCategory == true && !dto.CategoryId.HasValue)
            throw new ArgumentException("An expense category is required by your settings.");
        if (settings?.RequirePaymentMethod == true && !dto.PaymentMethodId.HasValue)
            throw new ArgumentException("A payment method is required by your settings.");

        await ValidateReferencesAsync(tenantId, ownerUserId, dto.CategoryId, dto.PaymentMethodId, cancellationToken);

        var before = new
        {
            entity.Title,
            entity.Description,
            entity.CategoryId,
            entity.Amount,
            entity.ExpenseDate,
            entity.PaymentMethodId,
            entity.PaymentReference,
            entity.PaidTo,
            entity.VendorName,
            entity.Notes,
            entity.Status
        };

        var expenseDate = NormalizeUtc(dto.ExpenseDate);
        entity.Title = dto.Title.Trim();
        entity.Description = dto.Description?.Trim();
        entity.CategoryId = dto.CategoryId;
        entity.Amount = decimal.Round(dto.Amount, 2, MidpointRounding.AwayFromZero);
        entity.ExpenseDate = expenseDate;
        entity.PaymentMethodId = dto.PaymentMethodId;
        entity.PaymentReference = dto.PaymentReference?.Trim();
        entity.PaidTo = dto.PaidTo?.Trim();
        entity.VendorName = dto.VendorName?.Trim();
        entity.Notes = dto.Notes?.Trim();
        entity.Status = dto.Status;
        entity.PaidAt = dto.Status == ExpenseStatus.Paid ? (entity.PaidAt ?? expenseDate) : null;
        entity.UpdatedByUserId = ownerUserId;
        entity.UpdatedByName = actor.DisplayName;
        entity.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _unitOfWork.SaveChangesAsync(ct);
            await _audit.LogAsync(tenantId, ownerUserId, "Expense", entity.Id, ExpenseAuditActions.Updated,
                $"Updated expense '{entity.Title}' ({entity.Amount:N2})", actor,
                new
                {
                    before,
                    after = new
                    {
                        entity.Title,
                        entity.Description,
                        entity.CategoryId,
                        entity.Amount,
                        entity.ExpenseDate,
                        entity.PaymentMethodId,
                        entity.PaymentReference,
                        entity.PaidTo,
                        entity.VendorName,
                        entity.Notes,
                        entity.Status
                    }
                }, ct);
        }, cancellationToken);

        return await GetByIdAsync(entity.Id, actor, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var entity = await _expenseRepo.Query()
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.Id == id, cancellationToken);
        if (entity == null) return false;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _expenseRepo.SoftDeleteAsync(entity.Id, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            await _audit.LogAsync(tenantId, ownerUserId, "Expense", entity.Id, ExpenseAuditActions.Deleted,
                $"Deleted expense '{entity.Title}' ({entity.Amount:N2})", actor,
                new { entity.Title, entity.Amount, entity.ExpenseDate, entity.CategoryId }, ct);
        }, cancellationToken);

        return true;
    }

    public async Task<ExpenseDto?> MarkPaidAsync(
        Guid id,
        MarkExpensePaidDto dto,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var entity = await _expenseRepo.Query()
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.Id == id, cancellationToken);
        if (entity == null) return null;

        if (dto.PaymentMethodId.HasValue)
            await ValidateReferencesAsync(tenantId, ownerUserId, null, dto.PaymentMethodId, cancellationToken);

        entity.Status = ExpenseStatus.Paid;
        entity.PaidAt = dto.PaidAt.HasValue ? NormalizeUtc(dto.PaidAt.Value) : DateTime.UtcNow;
        if (dto.PaymentMethodId.HasValue) entity.PaymentMethodId = dto.PaymentMethodId;
        if (!string.IsNullOrWhiteSpace(dto.PaymentReference)) entity.PaymentReference = dto.PaymentReference.Trim();
        if (!string.IsNullOrWhiteSpace(dto.Notes)) entity.Notes = dto.Notes.Trim();
        entity.UpdatedByUserId = ownerUserId;
        entity.UpdatedByName = actor.DisplayName;
        entity.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _unitOfWork.SaveChangesAsync(ct);
            await _audit.LogAsync(tenantId, ownerUserId, "Expense", entity.Id, ExpenseAuditActions.MarkedPaid,
                $"Marked expense '{entity.Title}' ({entity.Amount:N2}) as Paid", actor,
                new { entity.PaidAt, entity.PaymentMethodId, entity.PaymentReference }, ct);
        }, cancellationToken);

        return await GetByIdAsync(entity.Id, actor, cancellationToken);
    }

    public async Task<ExpenseDashboardDto> GetDashboardAsync(
        string? dateRange,
        DateTime? startDate,
        DateTime? endDate,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        await _seeder.EnsureTenantDefaultsAsync(tenantId, cancellationToken);

        var now = DateTime.UtcNow;
        var effectiveRange = string.IsNullOrWhiteSpace(dateRange) && !startDate.HasValue && !endDate.HasValue
            ? "this_month"
            : dateRange;
        var (resolvedStart, resolvedEnd) = ExpenseDateRangeHelper.ResolveRange(effectiveRange, startDate, endDate, now);
        var rangeStart = resolvedStart ?? new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var rangeEnd = resolvedEnd ?? ExpenseDateRangeHelper.EndOfDay(rangeStart.AddMonths(1).AddDays(-1));
        var (prevStart, prevEnd) = ExpenseDateRangeHelper.GetPreviousPeriod(rangeStart, rangeEnd);

        var (todayStart, todayEnd) = ExpenseDateRangeHelper.ResolveRange("today", null, null, now);
        var (weekStart, weekEnd) = ExpenseDateRangeHelper.ResolveRange("this_week", null, null, now);
        var (monthStart, monthEnd) = ExpenseDateRangeHelper.ResolveRange("this_month", null, null, now);
        var (yearStart, yearEnd) = ExpenseDateRangeHelper.ResolveRange("this_year", null, null, now);

        var baseQuery = _expenseRepo.Query().AsNoTracking()
            .Include(e => e.Category)
            .Include(e => e.PaymentMethod)
            .Include(e => e.RecurringExpense)
            .Include(e => e.Attachments)
            .Where(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId);

        var paidQuery = baseQuery.Where(e => e.Status == ExpenseStatus.Paid);

        var totalAllTime = await paidQuery.SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;
        var todayTotal = await paidQuery.Where(e => e.ExpenseDate >= todayStart && e.ExpenseDate <= todayEnd).SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;
        var weekTotal = await paidQuery.Where(e => e.ExpenseDate >= weekStart && e.ExpenseDate <= weekEnd).SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;
        var monthTotal = await paidQuery.Where(e => e.ExpenseDate >= monthStart && e.ExpenseDate <= monthEnd).SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;
        var yearTotal = await paidQuery.Where(e => e.ExpenseDate >= yearStart && e.ExpenseDate <= yearEnd).SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        var rangePaid = await paidQuery
            .Where(e => e.ExpenseDate >= rangeStart && e.ExpenseDate <= rangeEnd)
            .ToListAsync(cancellationToken);

        var selectedTotal = rangePaid.Sum(e => e.Amount);
        var selectedCount = rangePaid.Count;
        var periodDays = Math.Max(1, (rangeEnd.Date - rangeStart.Date).Days + 1);
        var avgDaily = decimal.Round(selectedTotal / periodDays, 2);

        var previousTotal = await paidQuery
            .Where(e => e.ExpenseDate >= prevStart && e.ExpenseDate <= prevEnd)
            .SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;
        var changePct = previousTotal > 0
            ? decimal.Round(((selectedTotal - previousTotal) / previousTotal) * 100m, 2)
            : (selectedTotal > 0 ? 100m : 0m);

        var unpaidQuery = baseQuery.Where(e => e.Status == ExpenseStatus.Unpaid);
        var unpaidCount = await unpaidQuery.CountAsync(cancellationToken);
        var unpaidAmount = await unpaidQuery.SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        var activeRecurringCount = await _recurringRepo.Query().AsNoTracking()
            .CountAsync(r => r.TenantId == tenantId && r.OwnerUserId == ownerUserId && r.Status == RecurringExpenseStatus.Active, cancellationToken);

        var categoryBreakdown = rangePaid
            .GroupBy(e => new
            {
                e.CategoryId,
                Name = e.Category?.Name ?? "Uncategorized",
                Icon = e.Category?.Icon ?? "category",
                Color = e.Category?.Color ?? "#64748b"
            })
            .Select(g => new ExpenseCategoryBreakdownDto
            {
                CategoryId = g.Key.CategoryId,
                CategoryName = g.Key.Name,
                Icon = g.Key.Icon,
                Color = g.Key.Color,
                Amount = decimal.Round(g.Sum(x => x.Amount), 2),
                Count = g.Count(),
                Percentage = selectedTotal > 0 ? decimal.Round((g.Sum(x => x.Amount) / selectedTotal) * 100m, 2) : 0m
            })
            .OrderByDescending(x => x.Amount)
            .ToList();

        var methodBreakdown = rangePaid
            .GroupBy(e => new
            {
                e.PaymentMethodId,
                Name = e.PaymentMethod?.Name ?? "Unspecified",
                Icon = e.PaymentMethod?.Icon ?? "payments"
            })
            .Select(g => new ExpensePaymentMethodBreakdownDto
            {
                PaymentMethodId = g.Key.PaymentMethodId,
                PaymentMethodName = g.Key.Name,
                Icon = g.Key.Icon,
                Amount = decimal.Round(g.Sum(x => x.Amount), 2),
                Count = g.Count(),
                Percentage = selectedTotal > 0 ? decimal.Round((g.Sum(x => x.Amount) / selectedTotal) * 100m, 2) : 0m
            })
            .OrderByDescending(x => x.Amount)
            .ToList();

        var twelveMonthsStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-11);
        var trendExpenses = await paidQuery
            .Where(e => e.ExpenseDate >= twelveMonthsStart && e.ExpenseDate <= monthEnd)
            .Select(e => new { e.ExpenseDate, e.Amount })
            .ToListAsync(cancellationToken);

        var monthlyTrends = new List<ExpenseTrendPointDto>();
        for (int i = 0; i < 12; i++)
        {
            var mStart = twelveMonthsStart.AddMonths(i);
            var mEnd = mStart.AddMonths(1);
            var bucket = trendExpenses.Where(e => e.ExpenseDate >= mStart && e.ExpenseDate < mEnd).ToList();
            monthlyTrends.Add(new ExpenseTrendPointDto
            {
                Label = mStart.ToString("MMM yyyy"),
                PeriodStart = mStart,
                Amount = decimal.Round(bucket.Sum(x => x.Amount), 2),
                Count = bucket.Count
            });
        }

        var recent = await baseQuery
            .OrderByDescending(e => e.ExpenseDate)
            .ThenByDescending(e => e.CreatedAt)
            .Take(8)
            .ToListAsync(cancellationToken);

        var settings = await _settingsRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.OwnerUserId == ownerUserId, cancellationToken);

        var budgetSummary = await _budgetService.GetSummaryAsync(actor, now, cancellationToken);

        return new ExpenseDashboardDto
        {
            CurrencyCode = settings?.CurrencyCode ?? "ETB",
            DateRange = string.IsNullOrWhiteSpace(effectiveRange) ? "custom" : effectiveRange,
            StartDate = rangeStart,
            EndDate = rangeEnd,
            TotalExpensesAllTime = decimal.Round(totalAllTime, 2),
            ExpensesToday = decimal.Round(todayTotal, 2),
            ExpensesThisWeek = decimal.Round(weekTotal, 2),
            ExpensesThisMonth = decimal.Round(monthTotal, 2),
            ExpensesThisYear = decimal.Round(yearTotal, 2),
            TotalForSelectedRange = decimal.Round(selectedTotal, 2),
            ExpenseCountForSelectedRange = selectedCount,
            AverageDailyExpense = avgDaily,
            PreviousPeriodTotal = decimal.Round(previousTotal, 2),
            PeriodChangePercent = changePct,
            UnpaidDueCount = unpaidCount,
            UnpaidDueAmount = decimal.Round(unpaidAmount, 2),
            ActiveRecurringCount = activeRecurringCount,
            HighestCategory = categoryBreakdown.FirstOrDefault(),
            RecentExpenses = recent.Select(MapExpense).ToList(),
            MonthlyTrends = monthlyTrends,
            CategoryDistribution = categoryBreakdown,
            PaymentMethodDistribution = methodBreakdown,
            BudgetAlerts = budgetSummary.Alerts
        };
    }

    public async Task<ExpenseAttachmentDto> UploadAttachmentAsync(
        Guid expenseId,
        IFormFile file,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var expense = await _expenseRepo.Query()
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.Id == expenseId, cancellationToken)
            ?? throw new KeyNotFoundException("Expense not found.");

        var settings = await _settingsRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.OwnerUserId == ownerUserId, cancellationToken);
        var maxMb = settings?.MaxAttachmentSizeMb ?? 10;

        var stored = await _storage.SaveAsync(tenantId, ownerUserId, file, maxMb, cancellationToken);

        var attachment = new ExpenseAttachment
        {
            TenantId = tenantId,
            OwnerUserId = ownerUserId,
            ExpenseId = expense.Id,
            FileName = stored.FileName,
            OriginalFileName = stored.OriginalFileName,
            ContentType = stored.ContentType,
            FileSizeBytes = stored.FileSizeBytes,
            StorageProvider = stored.StorageProvider,
            StoragePath = stored.StoragePath,
            UploadedByUserId = ownerUserId,
            UploadedByName = actor.DisplayName,
            UploadedAt = DateTime.UtcNow
        };

        await _attachmentRepo.AddAsync(attachment, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(tenantId, ownerUserId, "Expense", expenseId, ExpenseAuditActions.AttachmentUploaded,
            $"Uploaded receipt '{attachment.OriginalFileName}'", actor,
            new { attachment.Id, attachment.OriginalFileName, attachment.FileSizeBytes }, cancellationToken);

        return MapAttachment(attachment);
    }

    public async Task<List<ExpenseAttachmentDto>> GetAttachmentsAsync(
        Guid expenseId,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var expense = await _expenseRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.Id == expenseId, cancellationToken);
        if (expense == null) return [];

        var list = await _attachmentRepo.Query().AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.OwnerUserId == ownerUserId && a.ExpenseId == expenseId)
            .OrderByDescending(a => a.UploadedAt)
            .ToListAsync(cancellationToken);

        return list.Select(MapAttachment).ToList();
    }

    public async Task<(Stream Content, string ContentType, string DownloadName)?> DownloadAttachmentAsync(
        Guid expenseId,
        Guid attachmentId,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var attachment = await _attachmentRepo.Query().AsNoTracking()
            .Include(a => a.Expense)
            .FirstOrDefaultAsync(a =>
                a.TenantId == tenantId &&
                a.OwnerUserId == ownerUserId &&
                a.Expense.OwnerUserId == ownerUserId &&
                a.ExpenseId == expenseId &&
                a.Id == attachmentId, cancellationToken);
        if (attachment == null) return null;

        return await _storage.OpenReadAsync(
            tenantId,
            ownerUserId,
            attachment.StorageProvider,
            attachment.StoragePath,
            attachment.OriginalFileName,
            attachment.ContentType,
            cancellationToken);
    }

    public async Task<bool> DeleteAttachmentAsync(
        Guid expenseId,
        Guid attachmentId,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var attachment = await _attachmentRepo.Query()
            .Include(a => a.Expense)
            .FirstOrDefaultAsync(a =>
                a.TenantId == tenantId &&
                a.OwnerUserId == ownerUserId &&
                a.Expense.OwnerUserId == ownerUserId &&
                a.ExpenseId == expenseId &&
                a.Id == attachmentId, cancellationToken);
        if (attachment == null) return false;

        await _attachmentRepo.SoftDeleteAsync(attachment.Id, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _storage.DeleteAsync(attachment.StorageProvider, attachment.StoragePath, cancellationToken);

        await _audit.LogAsync(tenantId, ownerUserId, "Expense", expenseId, ExpenseAuditActions.AttachmentDeleted,
            $"Removed receipt '{attachment.OriginalFileName}'", actor,
            new { attachment.Id, attachment.OriginalFileName }, cancellationToken);

        return true;
    }

    private async Task ValidateReferencesAsync(Guid tenantId, string ownerUserId, Guid? categoryId, Guid? paymentMethodId, CancellationToken ct)
    {
        if (categoryId.HasValue)
        {
            var catAllowed = await _categoryRepo.Query().AsNoTracking()
                .AnyAsync(c => c.TenantId == tenantId &&
                               c.Id == categoryId.Value &&
                               (c.OwnerUserId == ownerUserId || (c.OwnerUserId == null && c.IsSystemDefault)), ct);
            if (!catAllowed)
                throw new ArgumentException("Selected expense category was not found or belongs to another user.");
        }

        if (paymentMethodId.HasValue)
        {
            var methodAllowed = await _methodRepo.Query().AsNoTracking()
                .AnyAsync(m => m.TenantId == tenantId &&
                               m.Id == paymentMethodId.Value &&
                               (m.OwnerUserId == ownerUserId || (m.OwnerUserId == null && m.IsSystemDefault)), ct);
            if (!methodAllowed)
                throw new ArgumentException("Selected payment method was not found or belongs to another user.");
        }
    }

    private Guid RequireTenantId()
    {
        if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant context is required.");
        return _currentTenant.TenantId.Value;
    }

    private static DateTime NormalizeUtc(DateTime date)
    {
        if (date.Kind == DateTimeKind.Utc) return date;
        if (date.Kind == DateTimeKind.Local) return date.ToUniversalTime();
        return DateTime.SpecifyKind(date, DateTimeKind.Utc);
    }

    public static ExpenseDto MapExpense(Expense e) => new()
    {
        Id = e.Id,
        Title = e.Title,
        Description = e.Description,
        CategoryId = e.CategoryId,
        CategoryName = e.Category?.Name,
        CategoryIcon = e.Category?.Icon,
        CategoryColor = e.Category?.Color,
        Amount = decimal.Round(e.Amount, 2),
        ExpenseDate = e.ExpenseDate,
        PaymentMethodId = e.PaymentMethodId,
        PaymentMethodName = e.PaymentMethod?.Name,
        PaymentMethodIcon = e.PaymentMethod?.Icon,
        PaymentReference = e.PaymentReference,
        PaidTo = e.PaidTo,
        VendorName = e.VendorName,
        Notes = e.Notes,
        Status = e.Status,
        PaidAt = e.PaidAt,
        RecurringExpenseId = e.RecurringExpenseId,
        RecurringExpenseTitle = e.RecurringExpense?.Title,
        RecurringPeriodKey = e.RecurringPeriodKey,
        IdempotencyKey = e.IdempotencyKey,
        CreatedByUserId = e.OwnerUserId ?? e.CreatedByUserId,
        CreatedByName = e.CreatedByName,
        UpdatedByName = e.UpdatedByName,
        CreatedAt = e.CreatedAt,
        UpdatedAt = e.UpdatedAt,
        AttachmentCount = e.Attachments?.Count(a => !a.IsDeleted) ?? 0,
        Attachments = e.Attachments?.Where(a => !a.IsDeleted).OrderByDescending(a => a.UploadedAt).Select(MapAttachment).ToList() ?? []
    };

    private static ExpenseAttachmentDto MapAttachment(ExpenseAttachment a) => new()
    {
        Id = a.Id,
        ExpenseId = a.ExpenseId,
        OriginalFileName = a.OriginalFileName,
        ContentType = a.ContentType,
        FileSizeBytes = a.FileSizeBytes,
        DownloadUrl = $"/api/expenses/{a.ExpenseId}/attachments/{a.Id}/download",
        UploadedByName = a.UploadedByName,
        UploadedAt = a.UploadedAt
    };
}
