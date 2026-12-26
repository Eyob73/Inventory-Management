using System.Security.Claims;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[Authorize]
[ApiController]
[Route("api")]
[Tags("Product Variants")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status500InternalServerError)]
public class ProductVariantsController : ControllerBase
{
    private readonly IProductVariantService _variantService;
    private readonly IPermissionService _permissionService;

    public ProductVariantsController(IProductVariantService variantService, IPermissionService permissionService)
    {
        _variantService = variantService;
        _permissionService = permissionService;
    }

    private async Task<bool> IncludeCostAsync(CancellationToken cancellationToken)
    {
        var userId = User?.FindFirstValue(ClaimTypes.NameIdentifier);
        return !string.IsNullOrEmpty(userId)
               && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManagePricing, cancellationToken);
    }

    [HttpGet("variants/attributes")]
    [RequirePermission(Permissions.Products.View)]
    [EndpointSummary("Retrieve tenant variant attributes and values")]
    [ProducesResponseType(typeof(IReadOnlyList<VariantAttributeDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<VariantAttributeDto>>> GetAttributes(CancellationToken cancellationToken = default)
    {
        var attributes = await _variantService.GetTenantAttributesAsync(cancellationToken);
        return Ok(attributes);
    }

    [HttpGet("variants")]
    [RequirePermission(Permissions.Products.View)]
    [EndpointSummary("Search and filter product variants")]
    [ProducesResponseType(typeof(PagedResponse<ProductVariantDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<ProductVariantDto>>> Search(
        [FromQuery] ProductVariantSearchFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var result = await _variantService.SearchAsync(filter, await IncludeCostAsync(cancellationToken), cancellationToken);
        return Ok(result);
    }

    [HttpGet("products/{productId:guid}/variants")]
    [RequirePermission(Permissions.Products.View)]
    [EndpointSummary("Retrieve variants for a specific product")]
    [ProducesResponseType(typeof(IReadOnlyList<ProductVariantDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ProductVariantDto>>> GetByProductId(
        Guid productId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var variants = await _variantService.GetByProductIdAsync(productId, await IncludeCostAsync(cancellationToken), cancellationToken);
            return Ok(variants);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpGet("variants/{id:guid}")]
    [RequirePermission(Permissions.Products.View)]
    [EndpointSummary("Retrieve an individual variant by ID")]
    [ProducesResponseType(typeof(ProductVariantDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductVariantDto>> GetById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var variant = await _variantService.GetByIdAsync(id, await IncludeCostAsync(cancellationToken), cancellationToken);
            return Ok(variant);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpPost("products/{productId:guid}/variants")]
    [RequirePermission(Permissions.Products.ManageVariants)]
    [EndpointSummary("Add a new variant to an existing product")]
    [ProducesResponseType(typeof(ProductVariantDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductVariantDto>> Create(
        Guid productId,
        [FromForm] CreateProductVariantDto dto,
        CancellationToken cancellationToken = default)
    {
        dto.ProductId = productId;
        try
        {
            var created = await _variantService.CreateVariantAsync(dto, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPut("variants/{id:guid}")]
    [RequirePermission(Permissions.Products.ManageVariants)]
    [EndpointSummary("Update a product variant")]
    [ProducesResponseType(typeof(ProductVariantDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductVariantDto>> Update(
        Guid id,
        [FromForm] UpdateProductVariantDto dto,
        CancellationToken cancellationToken = default)
    {
        if (dto.Id != Guid.Empty && dto.Id != id)
            return BadRequest("ID in URL does not match ID in request body.");

        dto.Id = id;
        try
        {
            var updated = await _variantService.UpdateVariantAsync(dto, cancellationToken);
            return Ok(updated);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPatch("variants/{id:guid}/status")]
    [RequirePermission(Permissions.Products.ManageVariants)]
    [EndpointSummary("Activate or deactivate a product variant")]
    [ProducesResponseType(typeof(ProductVariantDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductVariantDto>> SetStatus(
        Guid id,
        [FromBody] SetVariantStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var updated = await _variantService.SetActiveStatusAsync(id, dto.IsActive, cancellationToken);
            return Ok(updated);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpDelete("variants/{id:guid}")]
    [RequirePermission(Permissions.Products.ManageVariants)]
    [EndpointSummary("Remove a product variant safely (soft-delete if it has transaction history, permanent delete otherwise)")]
    [ProducesResponseType(typeof(DeleteVariantResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DeleteVariantResultDto>> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var performedBy = User?.FindFirstValue(ClaimTypes.Name)
                ?? User?.Identity?.Name
                ?? User?.FindFirstValue(ClaimTypes.Email)
                ?? User?.FindFirstValue(ClaimTypes.NameIdentifier);
            var result = await _variantService.DeleteVariantAsync(id, performedBy, cancellationToken);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

