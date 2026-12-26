using FluentValidation;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/expenses")]
[Tags("Expenses")]
[Authorize]
public class ExpensesController : ControllerBase
{
    private readonly IExpenseService _expenseService;
    private readonly IExpenseAuditService _auditService;
    private readonly IExpenseReportService _reportService;
    private readonly IExpenseSettingsService _settingsService;

    public ExpensesController(
        IExpenseService expenseService,
        IExpenseAuditService auditService,
        IExpenseReportService reportService,
        IExpenseSettingsService settingsService)
    {
        _expenseService = expenseService;
        _auditService = auditService;
        _reportService = reportService;
        _settingsService = settingsService;
    }

    [HttpGet("permissions")]
    [EndpointSummary("Get current user's effective expense permissions")]
    public async Task<ActionResult<ExpensePermissionsDto>> GetPermissions(
        [FromServices] Inventory_Management.Application.Interfaces.Services.IPermissionService permissionService,
        CancellationToken cancellationToken = default)
    {
        var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
        var effectiveAll = await permissionService.GetEffectivePermissionsAsync(actor.UserId, cancellationToken);
        var expenseEffective = effectiveAll
            .Where(p => ExpensePermissions.All.Contains(p, StringComparer.OrdinalIgnoreCase))
            .OrderBy(x => x)
            .ToList();

        return Ok(new ExpensePermissionsDto
        {
            Role = actor.PrimaryRole,
            CanView = effectiveAll.Contains(ExpensePermissions.View),
            CanCreate = effectiveAll.Contains(ExpensePermissions.Create),
            CanEdit = effectiveAll.Contains(ExpensePermissions.Edit),
            CanDelete = effectiveAll.Contains(ExpensePermissions.Delete),
            CanManageCategories = effectiveAll.Contains(ExpensePermissions.ManageCategories),
            CanManagePaymentMethods = effectiveAll.Contains(ExpensePermissions.ManagePaymentMethods),
            CanManageRecurring = effectiveAll.Contains(ExpensePermissions.ManageRecurring),
            CanManageBudgets = effectiveAll.Contains(ExpensePermissions.ManageBudgets),
            CanViewReports = effectiveAll.Contains(ExpensePermissions.ViewReports),
            CanExportReports = effectiveAll.Contains(ExpensePermissions.ExportReports),
            CanManageSettings = effectiveAll.Contains(ExpensePermissions.ManageSettings),
            OwnExpensesOnly = actor.IsSalesOnly,
            Permissions = expenseEffective
        });
    }

    [HttpGet("dashboard")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("Get real-time expense dashboard summaries and charts")]
    public async Task<ActionResult<ExpenseDashboardDto>> GetDashboard(
        [FromQuery] string? dateRange = "this_month",
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var dashboard = await _expenseService.GetDashboardAsync(dateRange, startDate, endDate, actor, cancellationToken);
            return Ok(dashboard);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
    }

    [HttpGet]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("List expenses with search, filtering, sorting, and pagination")]
    public async Task<ActionResult<PagedExpenseResult<ExpenseDto>>> GetExpenses(
        [FromQuery] ExpenseQueryDto query,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var result = await _expenseService.GetPagedAsync(query, actor, cancellationToken);
            return Ok(result);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("Get expense details by ID")]
    public async Task<ActionResult<ExpenseDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var item = await _expenseService.GetByIdAsync(id, actor, cancellationToken);
            return item == null ? NotFound(new { detail = "Expense not found." }) : Ok(item);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost]
    [Authorize(Policy = ExpenseAuthorizationPolicies.CreateExpenses)]
    [EndpointSummary("Record a new expense")]
    public async Task<ActionResult<ExpenseDto>> Create(
        [FromBody] CreateExpenseDto dto,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyHeader = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dto.IdempotencyKey) && !string.IsNullOrWhiteSpace(idempotencyHeader))
                dto.IdempotencyKey = idempotencyHeader.Trim();

            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var created = await _expenseService.CreateAsync(dto, actor, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)), errors = ex.Errors.Select(e => new { e.PropertyName, e.ErrorMessage }) }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.EditExpenses)]
    [EndpointSummary("Update an existing expense")]
    public async Task<ActionResult<ExpenseDto>> Update(
        Guid id,
        [FromBody] UpdateExpenseDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var updated = await _expenseService.UpdateAsync(id, dto, actor, cancellationToken);
            return updated == null ? NotFound(new { detail = "Expense not found." }) : Ok(updated);
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)), errors = ex.Errors.Select(e => new { e.PropertyName, e.ErrorMessage }) }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.DeleteExpenses)]
    [EndpointSummary("Delete (soft-archive) an expense")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var deleted = await _expenseService.DeleteAsync(id, actor, cancellationToken);
            return deleted ? NoContent() : NotFound(new { detail = "Expense not found." });
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("{id:guid}/mark-paid")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.EditExpenses)]
    [EndpointSummary("Mark an unpaid/scheduled expense as paid")]
    public async Task<ActionResult<ExpenseDto>> MarkPaid(
        Guid id,
        [FromBody] MarkExpensePaidDto? dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var updated = await _expenseService.MarkPaidAsync(id, dto ?? new MarkExpensePaidDto(), actor, cancellationToken);
            return updated == null ? NotFound(new { detail = "Expense not found." }) : Ok(updated);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
    }

    // ─── Attachments ──────────────────────────────────────────────────────────
    [HttpGet("{id:guid}/attachments")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("List receipt attachments for an expense")]
    public async Task<ActionResult<List<ExpenseAttachmentDto>>> GetAttachments(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _expenseService.GetAttachmentsAsync(id, actor, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("{id:guid}/attachments")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.CreateExpenses)]
    [RequestSizeLimit(12_582_912)] // 12 MB cap (allows 10 MB receipt + multipart overhead safely on 256 MB RAM)
    [EndpointSummary("Upload a receipt or invoice attachment")]
    public async Task<ActionResult<ExpenseAttachmentDto>> UploadAttachment(
        Guid id,
        IFormFile file,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var dto = await _expenseService.UploadAttachmentAsync(id, file, actor, cancellationToken);
            return Ok(dto);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
    }

    [HttpGet("{id:guid}/attachments/{attachmentId:guid}/download")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("Download a receipt or invoice attachment")]
    public async Task<IActionResult> DownloadAttachment(
        Guid id,
        Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var file = await _expenseService.DownloadAttachmentAsync(id, attachmentId, actor, cancellationToken);
            if (file == null) return NotFound(new { detail = "Attachment not found." });
            return File(file.Value.Content, file.Value.ContentType, file.Value.DownloadName);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpDelete("{id:guid}/attachments/{attachmentId:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.EditExpenses)]
    [EndpointSummary("Delete a receipt or invoice attachment")]
    public async Task<IActionResult> DeleteAttachment(
        Guid id,
        Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var deleted = await _expenseService.DeleteAttachmentAsync(id, attachmentId, actor, cancellationToken);
            return deleted ? NoContent() : NotFound(new { detail = "Attachment not found." });
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    // ─── Audit History ────────────────────────────────────────────────────────
    [HttpGet("{id:guid}/history")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("Get audit history for an expense")]
    public async Task<ActionResult<PagedExpenseResult<ExpenseAuditLogDto>>> GetExpenseHistory(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var existing = await _expenseService.GetByIdAsync(id, actor, cancellationToken);
            if (existing == null) return NotFound(new { detail = "Expense not found." });

            return Ok(await _auditService.GetLogsAsync(actor, "Expense", id, page: page, pageSize: pageSize, cancellationToken: cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpGet("history")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewReports)]
    [EndpointSummary("Get audit history across the Expense Tracker module")]
    public async Task<ActionResult<PagedExpenseResult<ExpenseAuditLogDto>>> GetAllHistory(
        [FromQuery] string? entityType = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _auditService.GetLogsAsync(actor, entityType, null, startDate, endDate, page, pageSize, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    // ─── Reports & Exports ────────────────────────────────────────────────────
    [HttpGet("reports")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewReports)]
    [EndpointSummary("Generate independent expense reports and analytics")]
    public async Task<ActionResult<ExpenseReportDto>> GetReport(
        [FromQuery] ExpenseReportQueryDto query,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _reportService.GenerateReportAsync(query, actor, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
    }

    [HttpGet("reports/export")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ExportReports)]
    [EnableRateLimiting("ExportLimiter")]
    [EndpointSummary("Export expense report as CSV, Excel, or PDF")]
    public async Task<IActionResult> ExportReport(
        [FromQuery] ExpenseReportQueryDto query,
        [FromQuery] string format = "csv",
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var (content, contentType, fileName) = await _reportService.ExportReportAsync(query, format, actor, cancellationToken);
            return File(content, contentType, fileName);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
    }

    // ─── Settings ─────────────────────────────────────────────────────────────
    [HttpGet("settings")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("Get tenant expense module settings")]
    public async Task<ActionResult<ExpenseSettingsDto>> GetSettings(CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _settingsService.GetSettingsAsync(actor, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPut("settings")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManageSettings)]
    [EndpointSummary("Update tenant expense module settings")]
    public async Task<ActionResult<ExpenseSettingsDto>> UpdateSettings(
        [FromBody] UpdateExpenseSettingsDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _settingsService.UpdateSettingsAsync(dto, actor, cancellationToken));
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)) }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
    }
}

