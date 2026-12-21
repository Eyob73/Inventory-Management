using FluentValidation;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/recurring-expenses")]
[Tags("Recurring Expenses")]
[Authorize(Policy = ExpenseAuthorizationPolicies.ManageRecurring)]
public class RecurringExpensesController : ControllerBase
{
    private readonly IRecurringExpenseService _service;
    private readonly ICurrentTenant _currentTenant;

    public RecurringExpensesController(IRecurringExpenseService service, ICurrentTenant currentTenant)
    {
        _service = service;
        _currentTenant = currentTenant;
    }

    [HttpGet]
    public async Task<ActionResult<PagedExpenseResult<RecurringExpenseDto>>> GetAll(
        [FromQuery] RecurringExpenseStatus? status = null,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] RecurrenceFrequency? frequency = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _service.GetPagedAsync(actor, status, categoryId, frequency, search, page, pageSize, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RecurringExpenseDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var item = await _service.GetByIdAsync(id, actor, cancellationToken);
            return item == null ? NotFound(new { detail = "Recurring expense template not found." }) : Ok(item);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<RecurringExpenseDto>> Create(
        [FromBody] SaveRecurringExpenseDto dto,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyHeader = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dto.IdempotencyKey) && !string.IsNullOrWhiteSpace(idempotencyHeader))
                dto.IdempotencyKey = idempotencyHeader.Trim();

            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var created = await _service.CreateAsync(dto, actor, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)) }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RecurringExpenseDto>> Update(
        Guid id,
        [FromBody] SaveRecurringExpenseDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var updated = await _service.UpdateAsync(id, dto, actor, cancellationToken);
            return updated == null ? NotFound(new { detail = "Recurring expense template not found." }) : Ok(updated);
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)) }); }
        catch (ArgumentException ex) { return BadRequest(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var deleted = await _service.DeleteAsync(id, actor, cancellationToken);
            return deleted ? NoContent() : NotFound(new { detail = "Recurring expense template not found." });
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("{id:guid}/pause")]
    public async Task<ActionResult<RecurringExpenseDto>> Pause(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var item = await _service.PauseAsync(id, actor, cancellationToken);
            return item == null ? NotFound(new { detail = "Recurring expense template not found." }) : Ok(item);
        }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("{id:guid}/resume")]
    public async Task<ActionResult<RecurringExpenseDto>> Resume(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var item = await _service.ResumeAsync(id, actor, cancellationToken);
            return item == null ? NotFound(new { detail = "Recurring expense template not found." }) : Ok(item);
        }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("{id:guid}/terminate")]
    public async Task<ActionResult<RecurringExpenseDto>> Terminate(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var item = await _service.TerminateAsync(id, actor, cancellationToken);
            return item == null ? NotFound(new { detail = "Recurring expense template not found." }) : Ok(item);
        }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("{id:guid}/generate")]
    public async Task<ActionResult<RecurringGenerationResultDto>> Generate(
        Guid id,
        [FromQuery] DateTime? upToDate = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _service.GenerateForTemplateAsync(id, upToDate, actor, cancellationToken));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { detail = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("process-due")]
    public async Task<ActionResult<RecurringGenerationResultDto>> ProcessDue(
        [FromQuery] DateTime? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
                return StatusCode(StatusCodes.Status403Forbidden, new { detail = "A valid tenant context is required." });

            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _service.ProcessDueForTenantAsync(_currentTenant.TenantId.Value, asOfDate, actor, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }
}

