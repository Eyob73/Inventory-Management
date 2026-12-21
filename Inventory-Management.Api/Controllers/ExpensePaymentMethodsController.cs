using FluentValidation;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/expense-payment-methods")]
[Tags("Expense Payment Methods")]
[Authorize]
public class ExpensePaymentMethodsController : ControllerBase
{
    private readonly IExpensePaymentMethodService _service;

    public ExpensePaymentMethodsController(IExpensePaymentMethodService service)
    {
        _service = service;
    }

    [HttpGet]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    public async Task<ActionResult<List<ExpensePaymentMethodDto>>> GetAll(
        [FromQuery] bool includeInactive = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _service.GetAllAsync(actor, includeInactive, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    public async Task<ActionResult<ExpensePaymentMethodDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var item = await _service.GetByIdAsync(id, actor, cancellationToken);
            return item == null ? NotFound(new { detail = "Payment method not found." }) : Ok(item);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManagePaymentMethods)]
    public async Task<ActionResult<ExpensePaymentMethodDto>> Create(
        [FromBody] SaveExpensePaymentMethodDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var created = await _service.CreateAsync(dto, actor, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)) }); }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManagePaymentMethods)]
    public async Task<ActionResult<ExpensePaymentMethodDto>> Update(
        Guid id,
        [FromBody] SaveExpensePaymentMethodDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var updated = await _service.UpdateAsync(id, dto, actor, cancellationToken);
            return updated == null ? NotFound(new { detail = "Payment method not found." }) : Ok(updated);
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)) }); }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("{id:guid}/toggle-active")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManagePaymentMethods)]
    public async Task<ActionResult<ExpensePaymentMethodDto>> ToggleActive(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var updated = await _service.ToggleActiveAsync(id, actor, cancellationToken);
            return updated == null ? NotFound(new { detail = "Payment method not found." }) : Ok(updated);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManagePaymentMethods)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var deleted = await _service.DeleteAsync(id, actor, cancellationToken);
            return deleted ? NoContent() : NotFound(new { detail = "Payment method not found." });
        }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }
}

