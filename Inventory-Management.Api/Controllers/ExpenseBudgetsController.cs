using FluentValidation;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/expense-budgets")]
[Tags("Expense Budgets")]
[Authorize(Policy = ExpenseAuthorizationPolicies.ManageBudgets)]
public class ExpenseBudgetsController : ControllerBase
{
    private readonly IExpenseBudgetService _service;

    public ExpenseBudgetsController(IExpenseBudgetService service)
    {
        _service = service;
    }

    [HttpGet("summary")]
    public async Task<ActionResult<ExpenseBudgetSummaryDto>> GetSummary(
        [FromQuery] DateTime? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _service.GetSummaryAsync(actor, referenceDate, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpGet]
    public async Task<ActionResult<List<ExpenseBudgetDto>>> GetAll(
        [FromQuery] Guid? categoryId = null,
        [FromQuery] BudgetPeriodType? periodType = null,
        [FromQuery] bool activeOnly = false,
        [FromQuery] DateTime? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _service.GetAllAsync(actor, categoryId, periodType, activeOnly, referenceDate, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ExpenseBudgetDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var item = await _service.GetByIdAsync(id, actor, cancellationToken);
            return item == null ? NotFound(new { detail = "Expense budget not found." }) : Ok(item);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<ExpenseBudgetDto>> Create(
        [FromBody] SaveExpenseBudgetDto dto,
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
    public async Task<ActionResult<ExpenseBudgetDto>> Update(
        Guid id,
        [FromBody] SaveExpenseBudgetDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var updated = await _service.UpdateAsync(id, dto, actor, cancellationToken);
            return updated == null ? NotFound(new { detail = "Expense budget not found." }) : Ok(updated);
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
            return deleted ? NoContent() : NotFound(new { detail = "Expense budget not found." });
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }
}

