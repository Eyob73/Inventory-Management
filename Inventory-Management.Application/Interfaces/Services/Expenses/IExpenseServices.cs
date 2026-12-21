using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Domain.Enums;
using Microsoft.AspNetCore.Http;

namespace Inventory_Management.Application.Interfaces.Services.Expenses;

public interface IExpenseDefaultSeederService
{
    Task EnsureTenantDefaultsAsync(Guid tenantId, CancellationToken cancellationToken = default);
}

public interface IExpenseAuditService
{
    Task LogAsync(
        Guid tenantId,
        string? ownerUserId,
        string entityType,
        Guid entityId,
        string action,
        string summary,
        ExpenseAuthorizationHelper.ExpenseUserContext? actor,
        object? changes = null,
        CancellationToken cancellationToken = default);

    Task<PagedExpenseResult<ExpenseAuditLogDto>> GetLogsAsync(
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        string? entityType = null,
        Guid? entityId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default);
}

public interface IExpenseCategoryService
{
    Task<List<ExpenseCategoryDto>> GetAllAsync(ExpenseAuthorizationHelper.ExpenseUserContext actor, bool includeInactive = true, CancellationToken cancellationToken = default);
    Task<ExpenseCategoryDto?> GetByIdAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseCategoryDto> CreateAsync(SaveExpenseCategoryDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseCategoryDto?> UpdateAsync(Guid id, SaveExpenseCategoryDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseCategoryDto?> ToggleActiveAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
}

public interface IExpensePaymentMethodService
{
    Task<List<ExpensePaymentMethodDto>> GetAllAsync(ExpenseAuthorizationHelper.ExpenseUserContext actor, bool includeInactive = true, CancellationToken cancellationToken = default);
    Task<ExpensePaymentMethodDto?> GetByIdAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpensePaymentMethodDto> CreateAsync(SaveExpensePaymentMethodDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpensePaymentMethodDto?> UpdateAsync(Guid id, SaveExpensePaymentMethodDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpensePaymentMethodDto?> ToggleActiveAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
}

public interface IExpenseService
{
    Task<PagedExpenseResult<ExpenseDto>> GetPagedAsync(ExpenseQueryDto query, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseDto?> GetByIdAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseDto> CreateAsync(CreateExpenseDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseDto?> UpdateAsync(Guid id, UpdateExpenseDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseDto?> MarkPaidAsync(Guid id, MarkExpensePaidDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseDashboardDto> GetDashboardAsync(string? dateRange, DateTime? startDate, DateTime? endDate, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseAttachmentDto> UploadAttachmentAsync(Guid expenseId, IFormFile file, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<List<ExpenseAttachmentDto>> GetAttachmentsAsync(Guid expenseId, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<(Stream Content, string ContentType, string DownloadName)?> DownloadAttachmentAsync(Guid expenseId, Guid attachmentId, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<bool> DeleteAttachmentAsync(Guid expenseId, Guid attachmentId, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
}

public interface IRecurringExpenseService
{
    Task<PagedExpenseResult<RecurringExpenseDto>> GetPagedAsync(ExpenseAuthorizationHelper.ExpenseUserContext actor, RecurringExpenseStatus? status, Guid? categoryId, RecurrenceFrequency? frequency, string? search, int page = 1, int pageSize = 25, CancellationToken cancellationToken = default);
    Task<RecurringExpenseDto?> GetByIdAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<RecurringExpenseDto> CreateAsync(SaveRecurringExpenseDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<RecurringExpenseDto?> UpdateAsync(Guid id, SaveRecurringExpenseDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<RecurringExpenseDto?> PauseAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<RecurringExpenseDto?> ResumeAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<RecurringExpenseDto?> TerminateAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<RecurringGenerationResultDto> GenerateForTemplateAsync(Guid id, DateTime? upToDateUtc, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<RecurringGenerationResultDto> ProcessDueForTenantAsync(Guid tenantId, DateTime? asOfDateUtc = null, ExpenseAuthorizationHelper.ExpenseUserContext? actor = null, CancellationToken cancellationToken = default);
}

public interface IExpenseBudgetService
{
    Task<List<ExpenseBudgetDto>> GetAllAsync(ExpenseAuthorizationHelper.ExpenseUserContext actor, Guid? categoryId = null, BudgetPeriodType? periodType = null, bool activeOnly = false, DateTime? referenceDate = null, CancellationToken cancellationToken = default);
    Task<ExpenseBudgetDto?> GetByIdAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseBudgetDto> CreateAsync(SaveExpenseBudgetDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseBudgetDto?> UpdateAsync(Guid id, SaveExpenseBudgetDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseBudgetSummaryDto> GetSummaryAsync(ExpenseAuthorizationHelper.ExpenseUserContext actor, DateTime? referenceDate = null, CancellationToken cancellationToken = default);
}

public interface IExpenseReportService
{
    Task<ExpenseReportDto> GenerateReportAsync(ExpenseReportQueryDto query, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<(byte[] Content, string ContentType, string FileName)> ExportReportAsync(ExpenseReportQueryDto query, string format, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
}

public interface IExpenseSettingsService
{
    Task<ExpenseSettingsDto> GetSettingsAsync(ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
    Task<ExpenseSettingsDto> UpdateSettingsAsync(UpdateExpenseSettingsDto dto, ExpenseAuthorizationHelper.ExpenseUserContext actor, CancellationToken cancellationToken = default);
}
