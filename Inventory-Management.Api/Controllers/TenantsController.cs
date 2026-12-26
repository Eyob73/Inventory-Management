using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Tenant;
using Inventory_Management.Application.Features.Tenants.Commands;
using Inventory_Management.Application.Features.Tenants.Queries;
using Inventory_Management.Domain.Constants;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Tags("Tenants")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status500InternalServerError)]
public class TenantsController : ControllerBase
{
    private readonly ISender _sender;

    public TenantsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [Authorize(Roles = AppRoles.SystemAdmin)]
    [EndpointSummary("Retrieve all tenants")]
    [EndpointDescription("Fetches a complete list of all registered SaaS customer organizations.")]
    [ProducesResponseType(typeof(IEnumerable<TenantDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<TenantDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var tenants = await _sender.Send(new GetAllTenantsQuery(), cancellationToken);
        return Ok(tenants);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Roles = AppRoles.SystemAdmin)]
    [EndpointSummary("Retrieve a tenant by ID")]
    [EndpointDescription("Fetches detailed information for a specific SaaS tenant by its unique identifier.")]
    [ProducesResponseType(typeof(TenantDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TenantDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        var tenant = await _sender.Send(new GetTenantByIdQuery(id), cancellationToken);
        return Ok(tenant);
    }

    [HttpPost]
    [Authorize(Roles = AppRoles.SystemAdmin)]
    [EndpointSummary("Create a new tenant")]
    [EndpointDescription("Registers a new SaaS customer tenant organization in the system.")]
    [ProducesResponseType(typeof(TenantDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TenantDto>> Create([FromBody] CreateTenantDto dto, CancellationToken cancellationToken = default)
    {
        var created = await _sender.Send(new CreateTenantCommand(dto), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpGet("mine")]
    [Authorize]
    [EndpointSummary("Retrieve current user's tenant")]
    [EndpointDescription("Fetches detailed information for the current user's SaaS tenant.")]
    [ProducesResponseType(typeof(TenantDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<TenantDto>> GetMyTenant(CancellationToken cancellationToken = default)
    {
        var tenantIdClaim = User.FindFirst("TenantId")?.Value;
        if (string.IsNullOrEmpty(tenantIdClaim) || !Guid.TryParse(tenantIdClaim, out var tenantId))
        {
            return Unauthorized("User does not belong to a tenant.");
        }

        var tenant = await _sender.Send(new GetMyTenantQuery(tenantId), cancellationToken);
        return Ok(tenant);
    }

    [HttpPut("mine")]
    [RequirePermission(Permissions.Settings.ManageCompany)]
    [EndpointSummary("Update current user's tenant")]
    [EndpointDescription("Updates the profile details of the current user's SaaS tenant.")]
    [ProducesResponseType(typeof(TenantDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<TenantDto>> UpdateMyTenant(
        [FromBody] UpdateMyTenantDto dto,
        [FromServices] Inventory_Management.Application.Interfaces.Services.IPermissionService permissionService,
        CancellationToken cancellationToken = default)
    {
        var tenantIdClaim = User.FindFirst("TenantId")?.Value;
        if (string.IsNullOrEmpty(tenantIdClaim) || !Guid.TryParse(tenantIdClaim, out var tenantId))
        {
            return Unauthorized("User does not belong to a tenant.");
        }

        // Preserve existing rule: changing financial integration toggle requires settings.financial.manage
        if (dto.PosPaymentVerificationEnabled.HasValue)
        {
            var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var canManageFinancial = !string.IsNullOrEmpty(userId)
                                     && await permissionService.HasPermissionAsync(userId, Permissions.Settings.ManageFinancial, cancellationToken);
            if (!canManageFinancial)
            {
                dto.PosPaymentVerificationEnabled = null;
            }
        }

        var updated = await _sender.Send(new UpdateMyTenantCommand(tenantId, dto), cancellationToken);
        return Ok(updated);
    }
}
