using System.Text.Json;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Repositories.Expenses;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services.Expenses;

public class ExpenseAuditService : IExpenseAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly IExpenseRepository<ExpenseAuditLog> _auditRepo;
    private readonly IExpenseUnitOfWork _unitOfWork;
    private readonly ICurrentTenant _currentTenant;

    public ExpenseAuditService(
        IExpenseRepository<ExpenseAuditLog> auditRepo,
        IExpenseUnitOfWork unitOfWork,
        ICurrentTenant currentTenant)
    {
        _auditRepo = auditRepo;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
    }

    public async Task LogAsync(
        Guid tenantId,
        string? ownerUserId,
        string entityType,
        Guid entityId,
        string action,
        string summary,
        ExpenseAuthorizationHelper.ExpenseUserContext? actor,
        object? changes = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveOwner = !string.IsNullOrWhiteSpace(ownerUserId)
            ? ownerUserId.Trim()
            : actor?.UserId?.Trim();

        var log = new ExpenseAuditLog
        {
            TenantId = tenantId,
            OwnerUserId = string.IsNullOrWhiteSpace(effectiveOwner) ? null : effectiveOwner,
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            Summary = summary.Length > 500 ? summary[..500] : summary,
            ChangesJson = changes != null ? JsonSerializer.Serialize(changes, JsonOptions) : null,
            PerformedByUserId = actor?.UserId ?? effectiveOwner ?? "system",
            PerformedByName = actor?.DisplayName ?? "System Scheduler",
            PerformedByRole = actor?.PrimaryRole ?? "System",
            TimestampUtc = DateTime.UtcNow
        };

        await _auditRepo.AddAsync(log, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<PagedExpenseResult<ExpenseAuditLogDto>> GetLogsAsync(
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        string? entityType = null,
        Guid? entityId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);

        var query = _auditRepo.Query().AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.OwnerUserId == ownerUserId);

        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(l => l.EntityType == entityType);
        if (entityId.HasValue)
            query = query.Where(l => l.EntityId == entityId.Value);
        if (startDate.HasValue)
            query = query.Where(l => l.TimestampUtc >= ExpenseDateRangeHelper.StartOfDay(startDate.Value));
        if (endDate.HasValue)
            query = query.Where(l => l.TimestampUtc <= ExpenseDateRangeHelper.EndOfDay(endDate.Value));

        var total = await query.CountAsync(cancellationToken);
        var safePage = Math.Max(1, page);
        var safeSize = Math.Clamp(pageSize, 1, 100);

        var items = await query
            .OrderByDescending(l => l.TimestampUtc)
            .Skip((safePage - 1) * safeSize)
            .Take(safeSize)
            .Select(l => new ExpenseAuditLogDto
            {
                Id = l.Id,
                EntityType = l.EntityType,
                EntityId = l.EntityId,
                Action = l.Action,
                Summary = l.Summary,
                ChangesJson = l.ChangesJson,
                PerformedByName = l.PerformedByName,
                PerformedByRole = l.PerformedByRole,
                TimestampUtc = l.TimestampUtc
            })
            .ToListAsync(cancellationToken);

        return new PagedExpenseResult<ExpenseAuditLogDto>
        {
            Items = items,
            TotalCount = total,
            Page = safePage,
            PageSize = safeSize
        };
    }

    private Guid RequireTenantId()
    {
        if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant context is required to access expense records.");
        return _currentTenant.TenantId.Value;
    }
}
