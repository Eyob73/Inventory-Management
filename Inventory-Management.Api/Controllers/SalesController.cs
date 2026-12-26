using System.Security.Claims;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Sale;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using Inventory_Management.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[Tags("Sales")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status500InternalServerError)]
public class SalesController : ControllerBase
{
    private readonly ISaleService _saleService;
    private readonly UserManager<AppUser> _userManager;
    private readonly IPermissionService _permissionService;

    public SalesController(ISaleService saleService, UserManager<AppUser> userManager, IPermissionService permissionService)
    {
        _saleService = saleService;
        _userManager = userManager;
        _permissionService = permissionService;
    }

    [HttpPost]
    [RequirePermission(Permissions.Sales.Create)]
    [EndpointSummary("Create a POS sales transaction")]
    [EndpointDescription("Validates stock availability, deducts inventory, and records a sales transaction.")]
    [ProducesResponseType(typeof(SaleDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SaleDto>> Create([FromBody] CreateSaleDto dto, CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            string? cashierName = null;

            var hasDiscount = dto.DiscountAmount > 0 || (dto.Items != null && dto.Items.Any(i => i.DiscountAmount > 0));
            if (hasDiscount)
            {
                if (string.IsNullOrEmpty(userId) || !await _permissionService.HasPermissionAsync(userId, Permissions.Sales.ApplyDiscount, cancellationToken))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to apply discounts." });
                }
            }

            if (!string.IsNullOrEmpty(userId))
            {
                var user = await _userManager.FindByIdAsync(userId);
                if (user != null)
                {
                    cashierName = !string.IsNullOrWhiteSpace(user.FirstName)
                        ? $"{user.FirstName} {user.LastName}".Trim()
                        : user.UserName;
                }
            }

            if (string.IsNullOrWhiteSpace(dto.IdempotencyKey))
                dto.IdempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();

            var includeCost = !string.IsNullOrEmpty(userId)
                              && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManagePricing, cancellationToken);
            var created = await _saleService.CreateSaleAsync(dto, userId, cashierName, includeCost);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
    }

    [HttpGet("paged")]
    [RequirePermission(Permissions.Sales.View)]
    [EndpointSummary("Retrieve paged sales history")]
    [EndpointDescription("Fetches a paged list of recorded sales with optional search, date preset/range, cashier, and status filters.")]
    [ProducesResponseType(typeof(PagedResponse<SaleDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<SaleDto>>> GetPaged([FromQuery] SaleFilterDto filter, CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var canViewAll = !string.IsNullOrEmpty(userId)
                         && await _permissionService.HasPermissionAsync(userId, Permissions.Sales.ViewAll, cancellationToken);
        var includeCost = !string.IsNullOrEmpty(userId)
                          && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManagePricing, cancellationToken);

        var pagedSales = await _saleService.GetPagedSalesAsync(filter, userId, canViewAll, includeCost);
        return Ok(pagedSales);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(Permissions.Sales.View)]
    [EndpointSummary("Retrieve a sale by ID")]
    [EndpointDescription("Fetches detailed information for a specific sales transaction by ID.")]
    [ProducesResponseType(typeof(SaleDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SaleDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var canViewAll = !string.IsNullOrEmpty(userId)
                             && await _permissionService.HasPermissionAsync(userId, Permissions.Sales.ViewAll, cancellationToken);
            var includeCost = !string.IsNullOrEmpty(userId)
                              && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManagePricing, cancellationToken);
            var sale = await _saleService.GetByIdAsync(id, includeCost);
            if (!canViewAll && !string.IsNullOrEmpty(userId) && !string.Equals(sale.UserId, userId, StringComparison.Ordinal))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to view other users' sales." });
            }
            return Ok(sale);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
    }

    [HttpPost("{id:guid}/return")]
    [RequirePermission(Permissions.Sales.Return)]
    [EndpointSummary("Process a partial or full sales return")]
    [EndpointDescription("Restores returned item quantities to their original cost batches and updates net revenue/COGS.")]
    [ProducesResponseType(typeof(SaleDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SaleDto>> ReturnItems(Guid id, [FromBody] SaleReturnRequestDto dto, CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var includeCost = !string.IsNullOrEmpty(userId)
                              && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManagePricing, cancellationToken);

            // Policy already validated Permissions.Sales.Return; pass privileged role token to domain guard.
            var updated = await _saleService.ReturnItemsAsync(id, dto, userId, AppRoles.Admin);
            if (!includeCost)
            {
                updated = await _saleService.GetByIdAsync(id, includeCost: false);
            }
            return Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission(Permissions.Sales.Cancel)]
    [EndpointSummary("Cancel a sale transaction")]
    [EndpointDescription("Cancels a completed sales transaction and safely restores product stock.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Cancel(Guid id)
    {
        try
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

            // Policy already validated Permissions.Sales.Cancel; pass privileged role token to domain guard.
            await _saleService.CancelSaleAsync(id, userId, AppRoles.Admin);
            return NoContent();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }
}
