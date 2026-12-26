using System.Security.Claims;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Inventory;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/inventory")]
[Tags("Inventory")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status500InternalServerError)]
public class InventoryController : ControllerBase
{
    private readonly IInventoryService _inventoryService;
    private readonly IPermissionService _permissionService;

    public InventoryController(IInventoryService inventoryService, IPermissionService permissionService)
    {
        _inventoryService = inventoryService;
        _permissionService = permissionService;
    }

    [HttpGet("transactions")]
    [RequirePermission(Permissions.Inventory.ViewMovements)]
    [EndpointSummary("Retrieve inventory transactions")]
    [ProducesResponseType(typeof(PagedResponse<InventoryTransactionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<InventoryTransactionDto>>> GetTransactions(
        [FromQuery] InventoryTransactionFilterDto filter)
    {
        var result = await _inventoryService.GetTransactionsAsync(filter);
        return Ok(result);
    }

    [HttpGet("products/{productId:guid}")]
    [RequirePermission(Permissions.Inventory.View)]
    [EndpointSummary("Retrieve current stock and recent movements for a product")]
    [ProducesResponseType(typeof(ProductStockDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProductStockDto>> GetProductStock(Guid productId)
    {
        try
        {
            var stock = await _inventoryService.GetProductStockAsync(productId);
            return Ok(stock);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpGet("batches")]
    [RequirePermission(Permissions.Inventory.View)]
    [EndpointSummary("Retrieve stock cost batches")]
    [ProducesResponseType(typeof(PagedResponse<StockBatchDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<StockBatchDto>>> GetBatches(
        [FromQuery] StockBatchFilterDto filter)
    {
        var result = await _inventoryService.GetBatchesAsync(filter);
        return Ok(result);
    }

    [HttpGet("products/{productId:guid}/batches")]
    [RequirePermission(Permissions.Inventory.View)]
    [EndpointSummary("Retrieve stock cost batches and summary for a product")]
    [ProducesResponseType(typeof(ProductStockBatchesSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProductStockBatchesSummaryDto>> GetProductBatches(
        Guid productId,
        [FromQuery] Guid? productVariantId = null,
        [FromQuery] bool includeDepleted = false)
    {
        try
        {
            var result = await _inventoryService.GetProductBatchesAsync(productId, productVariantId, includeDepleted);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpPost("adjustments")]
    [RequirePermission(Permissions.Inventory.Adjust, Permissions.Inventory.AddStock, Permissions.Inventory.RemoveStock)]
    [EndpointSummary("Create a stock adjustment")]
    [ProducesResponseType(typeof(ProductStockDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ProductStockDto>> Adjust([FromBody] CreateStockAdjustmentDto dto, CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId))
                return Unauthorized();

            var hasFullAdjust = await _permissionService.HasPermissionAsync(userId, Permissions.Inventory.Adjust, cancellationToken);
            if (!hasFullAdjust)
            {
                if (dto.Quantity > 0)
                {
                    if (!await _permissionService.HasPermissionAsync(userId, Permissions.Inventory.AddStock, cancellationToken))
                        return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to add stock." });
                }
                else if (dto.Quantity < 0)
                {
                    if (!await _permissionService.HasPermissionAsync(userId, Permissions.Inventory.RemoveStock, cancellationToken))
                        return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to remove stock." });
                }
                else
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to adjust stock." });
                }
            }

            var idempotencyKey = !string.IsNullOrWhiteSpace(dto.IdempotencyKey)
                ? dto.IdempotencyKey
                : Request.Headers["Idempotency-Key"].FirstOrDefault();

            await _inventoryService.AdjustStockAsync(
                dto.ProductId,
                dto.ProductVariantId,
                dto.Quantity,
                dto.Notes,
                userId,
                dto.UnitCost,
                dto.StockBatchId,
                dto.BatchNumber,
                idempotencyKey);
            var stock = await _inventoryService.GetProductStockAsync(dto.ProductId);
            return Ok(stock);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }
}
