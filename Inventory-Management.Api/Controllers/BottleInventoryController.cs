using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.Features.BottleInventory.Commands;
using Inventory_Management.Application.Features.BottleInventory.DTOs;
using Inventory_Management.Application.Features.BottleInventory.Queries;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Api.Filters;
using Inventory_Management.Domain.Constants;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
[RequireBottleManagement]
public class BottleInventoryController : ControllerBase
{
    private readonly IMediator _mediator;

    public BottleInventoryController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [RequirePermission(Permissions.Bottles.View, Permissions.Bottles.Adjust, Permissions.Bottles.AddFull, Permissions.Bottles.RemoveFull)]
    public async Task<ActionResult<List<BottleInventoryDto>>> GetAll()
    {
        return Ok(await _mediator.Send(new GetBottleInventoryQuery()));
    }

    [HttpGet("paged")]
    [RequirePermission(Permissions.Bottles.View, Permissions.Bottles.Adjust, Permissions.Bottles.AddFull, Permissions.Bottles.RemoveFull)]
    public async Task<ActionResult<PagedResponse<BottleInventoryDto>>> GetPaged([FromQuery] PagedRequest request)
    {
        return Ok(await _mediator.Send(new GetPagedBottleInventoryQuery(request)));
    }

    [RequirePermission(Permissions.Bottles.Adjust)]
    [HttpPost("adjust")]
    public async Task<ActionResult> Adjust([FromBody] AdjustBottleInventoryCommand command)
    {
        try
        {
            command.User = User.Identity?.Name ?? "System";
            if (string.IsNullOrWhiteSpace(command.IdempotencyKey))
                command.IdempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();

            var result = await _mediator.Send(command);
            if (!result) return NotFound(new { detail = "Bottle inventory record not found." });
            return Ok();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }

    [RequirePermission(Permissions.Bottles.AddFull)]
    [HttpPost("add-full")]
    public async Task<ActionResult<BottleInventoryDto>> AddFull([FromBody] AddFullBottlesCommand command)
    {
        try
        {
            command.User = User.Identity?.Name ?? "System";
            if (string.IsNullOrWhiteSpace(command.IdempotencyKey))
                command.IdempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();

            var result = await _mediator.Send(command);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }

    [RequirePermission(Permissions.Bottles.RemoveFull)]
    [HttpPost("decrease-full")]
    public async Task<ActionResult<BottleInventoryDto>> DecreaseFull([FromBody] DecreaseFullBottlesCommand command)
    {
        try
        {
            command.User = User.Identity?.Name ?? "System";
            if (string.IsNullOrWhiteSpace(command.IdempotencyKey))
                command.IdempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();

            var result = await _mediator.Send(command);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }
}
