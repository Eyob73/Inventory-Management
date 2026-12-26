using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.Features.BottleTypes.Commands;
using Inventory_Management.Application.Features.BottleTypes.DTOs;
using Inventory_Management.Application.Features.BottleTypes.Queries;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Domain.Constants;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Inventory_Management.Api.Filters;

namespace Inventory_Management.Api.Controllers;

[Authorize]
[RequireBottleManagement]
[ApiController]
[Route("api/[controller]")]
public class BottleTypesController : ControllerBase
{
    private readonly IMediator _mediator;

    public BottleTypesController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [RequirePermission(Permissions.Bottles.View, Permissions.Bottles.ManageDeposits)]
    public async Task<ActionResult<List<BottleTypeDto>>> GetAll()
    {
        return Ok(await _mediator.Send(new GetBottleTypesQuery()));
    }

    [HttpGet("paged")]
    [RequirePermission(Permissions.Bottles.View, Permissions.Bottles.ManageDeposits)]
    public async Task<ActionResult<PagedResponse<BottleTypeDto>>> GetPaged([FromQuery] PagedRequest request)
    {
        return Ok(await _mediator.Send(new GetPagedBottleTypesQuery(request)));
    }

    [HttpPost]
    [RequirePermission(Permissions.Bottles.ManageDeposits)]
    public async Task<ActionResult<Guid>> Create([FromBody] CreateBottleTypeCommand command)
    {
        try
        {
            var id = await _mediator.Send(command);
            return Ok(id);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { detail = ex.Message });
        }
    }

    [HttpPut("{id}")]
    [RequirePermission(Permissions.Bottles.ManageDeposits)]
    public async Task<ActionResult> Update(Guid id, [FromBody] UpdateBottleTypeCommand command)
    {
        if (id != command.Id) return BadRequest();
        try
        {
            var result = await _mediator.Send(command);
            if (!result) return NotFound();
            return NoContent();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { detail = ex.Message });
        }
    }

    [HttpDelete("{id}")]
    [RequirePermission(Permissions.Bottles.ManageDeposits)]
    public async Task<ActionResult> Delete(Guid id)
    {
        try
        {
            var result = await _mediator.Send(new DeleteBottleTypeCommand { Id = id });
            if (!result) return NotFound(new { detail = "Bottle type not found." });
            return NoContent();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { detail = ex.Message });
        }
    }
}
