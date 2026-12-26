using System.Security.Claims;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Features.Products.Commands;
using Inventory_Management.Application.Features.Products.Queries;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
[Tags("Products")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status500InternalServerError)]
public class ProductsController : ControllerBase
{
    private readonly ISender _sender;
    private readonly IPermissionService _permissionService;

    public ProductsController(ISender sender, IPermissionService permissionService)
    {
        _sender = sender;
        _permissionService = permissionService;
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);

    private async Task<bool> IncludeCostAsync(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        return !string.IsNullOrEmpty(userId)
               && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManagePricing, cancellationToken);
    }

    [HttpGet]
    [RequirePermission(Permissions.Products.View)]
    [EndpointSummary("Retrieve all products")]
    [EndpointDescription("Fetches a complete un-paged list of all products in the inventory.")]
    [ProducesResponseType(typeof(IEnumerable<ProductDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<ProductDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var products = await _sender.Send(new GetAllProductsQuery(await IncludeCostAsync(cancellationToken)), cancellationToken);
        return Ok(products);
    }

    [HttpGet("paged")]
    [RequirePermission(Permissions.Products.View)]
    [EndpointSummary("Retrieve paginated products")]
    [EndpointDescription("Fetches a paginated list of products for efficient high-volume browsing.")]
    [ProducesResponseType(typeof(PagedResponse<ProductDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<ProductDto>>> GetPaged([FromQuery] PagedRequest request, CancellationToken cancellationToken = default)
    {
        var result = await _sender.Send(new GetPagedProductsQuery(request, await IncludeCostAsync(cancellationToken)), cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(Permissions.Products.View)]
    [EndpointSummary("Retrieve a product by ID")]
    [EndpointDescription("Fetches detailed product information including SKU, pricing, and stock quantity by ID.")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var product = await _sender.Send(new GetProductByIdQuery(id, await IncludeCostAsync(cancellationToken)), cancellationToken);
            return Ok(product);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpGet("barcode/{barcode}")]
    [RequirePermission(Permissions.Products.View)]
    [EndpointSummary("Retrieve a product by Barcode")]
    [EndpointDescription("Fetches detailed product information using its barcode for POS integration.")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetByBarcode(string barcode, CancellationToken cancellationToken = default)
    {
        try
        {
            var product = await _sender.Send(new GetProductByBarcodeQuery(barcode, await IncludeCostAsync(cancellationToken)), cancellationToken);
            return Ok(product);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpPost]
    [RequirePermission(Permissions.Products.Create)]
    [EndpointSummary("Create a new product")]
    [EndpointDescription("Adds a new product item to the inventory catalog.")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ProductDto>> Create([FromForm] CreateProductDto dto, CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = CurrentUserId();
            var hasImages = !string.IsNullOrEmpty(userId)
                            && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManageImages, cancellationToken);
            var hasVariants = !string.IsNullOrEmpty(userId)
                              && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManageVariants, cancellationToken);
            var hasPricing = await IncludeCostAsync(cancellationToken);

            if ((dto.Image != null || (dto.VariantImages != null && dto.VariantImages.Count > 0)) && !hasImages)
                return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to manage product images." });

            if ((dto.HasVariants || (!string.IsNullOrWhiteSpace(dto.VariantsJson) && dto.VariantsJson.Trim() != "[]")) && !hasVariants)
                return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to manage product variants." });

            if (!hasPricing)
            {
                dto.Cost = 0;
            }

            var created = await _sender.Send(new CreateProductCommand(dto), cancellationToken);
            if (!hasPricing) created.Cost = 0;
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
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

    [HttpPut("{id:guid}")]
    [RequirePermission(Permissions.Products.Edit)]
    [EndpointSummary("Update an existing product")]
    [EndpointDescription("Updates product properties such as price, cost, SKU, category, or stock level.")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> Update(Guid id, [FromForm] UpdateProductDto dto, CancellationToken cancellationToken = default)
    {
        if (id != dto.Id)
            return BadRequest("ID in URL does not match ID in request body.");

        try
        {
            var userId = CurrentUserId();
            var hasImages = !string.IsNullOrEmpty(userId)
                            && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManageImages, cancellationToken);
            var hasVariants = !string.IsNullOrEmpty(userId)
                              && await _permissionService.HasPermissionAsync(userId, Permissions.Products.ManageVariants, cancellationToken);
            var hasPricing = await IncludeCostAsync(cancellationToken);

            var existing = await _sender.Send(new GetProductByIdQuery(id, IncludeCost: true), cancellationToken);

            if ((dto.Image != null || dto.RemoveImage || (dto.VariantImages != null && dto.VariantImages.Count > 0)) && !hasImages)
                return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to manage product images." });

            if (!hasPricing)
            {
                if (dto.Price != existing.Price)
                    return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to modify product prices or costs." });
                // Preserve existing cost when user cannot view/manage cost
                dto.Cost = existing.Cost;
            }

            if (!hasVariants && dto.HasVariants != existing.HasVariants)
                return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to manage product variants." });

            if (!hasVariants && dto.VariantsJson != null)
            {
                // Allow omitted or unchanged variants payload when editing basic fields
                dto.VariantsJson = null;
            }

            var performedBy = User?.FindFirstValue(ClaimTypes.Name)
                ?? User?.Identity?.Name
                ?? User?.FindFirstValue(ClaimTypes.Email)
                ?? userId;
            var updated = await _sender.Send(new UpdateProductCommand(dto, performedBy), cancellationToken);
            if (!hasPricing) updated.Cost = 0;
            return Ok(updated);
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

    [HttpDelete("{id:guid}")]
    [RequirePermission(Permissions.Products.Delete)]
    [EndpointSummary("Delete a product")]
    [EndpointDescription("Removes a product from the inventory catalog by ID.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            await _sender.Send(new DeleteProductCommand(id), cancellationToken);
            return NoContent();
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
