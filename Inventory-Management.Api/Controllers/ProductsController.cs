using System.Security.Claims;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Features.Products.Commands;
using Inventory_Management.Application.Features.Products.Queries;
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

    public ProductsController(ISender sender)
    {
        _sender = sender;
    }

    private bool IncludeCost()
        => !(User?.IsInRole("Sales") == true && User?.IsInRole("Admin") != true && User?.IsInRole("Manager") != true);

    [HttpGet]
    [EndpointSummary("Retrieve all products")]
    [EndpointDescription("Fetches a complete un-paged list of all products in the inventory.")]
    [ProducesResponseType(typeof(IEnumerable<ProductDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<ProductDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var products = await _sender.Send(new GetAllProductsQuery(IncludeCost()), cancellationToken);
        return Ok(products);
    }

    [HttpGet("paged")]
    [EndpointSummary("Retrieve paginated products")]
    [EndpointDescription("Fetches a paginated list of products for efficient high-volume browsing.")]
    [ProducesResponseType(typeof(PagedResponse<ProductDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<ProductDto>>> GetPaged([FromQuery] PagedRequest request, CancellationToken cancellationToken = default)
    {
        var result = await _sender.Send(new GetPagedProductsQuery(request, IncludeCost()), cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    [EndpointSummary("Retrieve a product by ID")]
    [EndpointDescription("Fetches detailed product information including SKU, pricing, and stock quantity by ID.")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var product = await _sender.Send(new GetProductByIdQuery(id, IncludeCost()), cancellationToken);
            return Ok(product);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpGet("barcode/{barcode}")]
    [EndpointSummary("Retrieve a product by Barcode")]
    [EndpointDescription("Fetches detailed product information using its barcode for POS integration.")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetByBarcode(string barcode, CancellationToken cancellationToken = default)
    {
        try
        {
            var product = await _sender.Send(new GetProductByBarcodeQuery(barcode, IncludeCost()), cancellationToken);
            return Ok(product);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager")]
    [EndpointSummary("Create a new product")]
    [EndpointDescription("Adds a new product item to the inventory catalog.")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ProductDto>> Create([FromForm] CreateProductDto dto, CancellationToken cancellationToken = default)
    {
        try
        {
            var created = await _sender.Send(new CreateProductCommand(dto), cancellationToken);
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
    [Authorize(Roles = "Admin,Manager")]
    [EndpointSummary("Update an existing product")]
    [EndpointDescription("Updates product properties such as price, cost, SKU, category, or stock level.")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> Update(Guid id, [FromForm] UpdateProductDto dto, CancellationToken cancellationToken = default)
    {
        if (id != dto.Id)
            return BadRequest("ID in URL does not match ID in request body.");

        try
        {
            var performedBy = User?.FindFirstValue(ClaimTypes.Name)
                ?? User?.Identity?.Name
                ?? User?.FindFirstValue(ClaimTypes.Email)
                ?? User?.FindFirstValue(ClaimTypes.NameIdentifier);
            var updated = await _sender.Send(new UpdateProductCommand(dto, performedBy), cancellationToken);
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
    [Authorize(Roles = "Admin")]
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
