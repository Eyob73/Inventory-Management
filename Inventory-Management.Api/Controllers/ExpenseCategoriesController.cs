using FluentValidation;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/expense-categories")]
[Tags("Expense Categories")]
[Authorize]
public class ExpenseCategoriesController : ControllerBase
{
    private readonly IExpenseCategoryService _categoryService;
    private readonly IExpenseService _expenseService;

    public ExpenseCategoriesController(
        IExpenseCategoryService categoryService,
        IExpenseService expenseService)
    {
        _categoryService = categoryService;
        _expenseService = expenseService;
    }

    [HttpGet]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("List expense categories")]
    public async Task<ActionResult<List<ExpenseCategoryDto>>> GetAll(
        [FromQuery] bool includeInactive = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _categoryService.GetAllAsync(actor, includeInactive, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    public async Task<ActionResult<ExpenseCategoryDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var item = await _categoryService.GetByIdAsync(id, actor, cancellationToken);
            return item == null ? NotFound(new { detail = "Expense category not found." }) : Ok(item);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpGet("{id:guid}/expenses")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ViewExpenses)]
    [EndpointSummary("List expenses belonging to a category")]
    public async Task<ActionResult<PagedExpenseResult<ExpenseDto>>> GetCategoryExpenses(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            return Ok(await _expenseService.GetPagedAsync(new ExpenseQueryDto { CategoryId = id, Page = page, PageSize = pageSize }, actor, cancellationToken));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManageCategories)]
    public async Task<ActionResult<ExpenseCategoryDto>> Create(
        [FromBody] SaveExpenseCategoryDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var created = await _categoryService.CreateAsync(dto, actor, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)) }); }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManageCategories)]
    public async Task<ActionResult<ExpenseCategoryDto>> Update(
        Guid id,
        [FromBody] SaveExpenseCategoryDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var updated = await _categoryService.UpdateAsync(id, dto, actor, cancellationToken);
            return updated == null ? NotFound(new { detail = "Expense category not found." }) : Ok(updated);
        }
        catch (ValidationException ex) { return BadRequest(new { detail = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)) }); }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpPost("{id:guid}/toggle-active")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManageCategories)]
    public async Task<ActionResult<ExpenseCategoryDto>> ToggleActive(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var updated = await _categoryService.ToggleActiveAsync(id, actor, cancellationToken);
            return updated == null ? NotFound(new { detail = "Expense category not found." }) : Ok(updated);
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = ExpenseAuthorizationPolicies.ManageCategories)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = ExpenseAuthorizationHelper.BuildUserContext(User);
            var deleted = await _categoryService.DeleteAsync(id, actor, cancellationToken);
            return deleted ? NoContent() : NotFound(new { detail = "Expense category not found." });
        }
        catch (InvalidOperationException ex) { return Conflict(new { detail = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message }); }
    }
}

