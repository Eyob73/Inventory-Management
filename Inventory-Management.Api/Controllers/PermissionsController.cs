using System.Security.Claims;
using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Permission;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/permissions")]
[Authorize]
[Tags("Permissions")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status500InternalServerError)]
public class PermissionsController : ControllerBase
{
    private readonly IPermissionService _permissionService;

    public PermissionsController(IPermissionService permissionService)
    {
        _permissionService = permissionService;
    }

    [HttpGet("me")]
    [EndpointSummary("Retrieve effective permissions for the current user")]
    [ProducesResponseType(typeof(MyPermissionsDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<MyPermissionsDto>> GetMyPermissions(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _permissionService.GetMyPermissionsAsync(User, cancellationToken);
            return Ok(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { detail = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
    }

    [HttpGet("catalog")]
    [RequirePermission(Permissions.Users.ManagePermissions)]
    [EndpointSummary("Retrieve all available system permissions grouped by category")]
    [ProducesResponseType(typeof(IReadOnlyList<PermissionCategoryGroupDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PermissionCategoryGroupDto>>> GetCatalog(CancellationToken cancellationToken = default)
    {
        var catalog = await _permissionService.GetCatalogAsync(cancellationToken);
        return Ok(catalog);
    }

    [HttpGet("roles")]
    [RequirePermission(Permissions.Users.ManagePermissions)]
    [EndpointSummary("Retrieve role permission matrices")]
    [ProducesResponseType(typeof(IReadOnlyList<RolePermissionsDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<RolePermissionsDto>>> GetRoles(
        [FromQuery] Guid? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        var isSystemAdmin = User.IsInRole(AppRoles.SystemAdmin);
        var roles = await _permissionService.GetRolesAsync(tenantId, isSystemAdmin, cancellationToken);
        return Ok(roles);
    }

    [HttpPut("roles/{roleId}")]
    [RequirePermission(Permissions.Users.ManagePermissions)]
    [EndpointSummary("Update default permissions for a role")]
    [ProducesResponseType(typeof(RolePermissionsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RolePermissionsDto>> UpdateRolePermissions(
        string roleId,
        [FromBody] UpdateRolePermissionsRequestDto request,
        [FromQuery] Guid? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var updated = await _permissionService.UpdateRolePermissionsAsync(roleId, request, BuildActor(), tenantId, cancellationToken);
            return Ok(updated);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message });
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

    [HttpGet("users")]
    [RequirePermission(Permissions.Users.ManagePermissions)]
    [EndpointSummary("Search and filter users with permission summaries")]
    [ProducesResponseType(typeof(PagedResponse<UserPermissionSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<UserPermissionSummaryDto>>> GetUsers(
        [FromQuery] PermissionUserFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var isSystemAdmin = User.IsInRole(AppRoles.SystemAdmin);
        var result = await _permissionService.GetUsersPagedAsync(filter, isSystemAdmin, cancellationToken);
        return Ok(result);
    }

    [HttpGet("users/{userId}")]
    [RequirePermission(Permissions.Users.ManagePermissions)]
    [EndpointSummary("Retrieve a user's inherited, overridden, and effective permissions")]
    [ProducesResponseType(typeof(UserPermissionDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserPermissionDetailDto>> GetUserPermissions(string userId, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _permissionService.GetUserPermissionsAsync(userId, BuildActor(), cancellationToken);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message });
        }
    }

    [HttpPut("users/{userId}")]
    [RequirePermission(Permissions.Users.ManagePermissions)]
    [EndpointSummary("Save individual permission overrides for a user")]
    [ProducesResponseType(typeof(UserPermissionDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserPermissionDetailDto>> UpdateUserPermissions(
        string userId,
        [FromBody] UpdateUserPermissionsRequestDto request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _permissionService.UpdateUserPermissionsAsync(userId, request, BuildActor(), cancellationToken);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message });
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

    [HttpPost("users/{userId}/role")]
    [RequirePermission(Permissions.Users.AssignRoles)]
    [EndpointSummary("Assign a role to a user")]
    [ProducesResponseType(typeof(UserPermissionDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserPermissionDetailDto>> AssignUserRole(
        string userId,
        [FromBody] AssignUserRoleRequestDto request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _permissionService.AssignUserRoleAsync(userId, request, BuildActor(), cancellationToken);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { detail = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message });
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

    [HttpGet("audit-logs")]
    [RequirePermission(Permissions.Users.ManagePermissions)]
    [EndpointSummary("Retrieve permission change audit logs")]
    [ProducesResponseType(typeof(PagedResponse<PermissionAuditLogDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<PermissionAuditLogDto>>> GetAuditLogs(
        [FromQuery] PermissionAuditFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var isSystemAdmin = User.IsInRole(AppRoles.SystemAdmin);
        var logs = await _permissionService.GetAuditLogsAsync(filter, isSystemAdmin, cancellationToken);
        return Ok(logs);
    }

    private PermissionActorContext BuildActor()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim() ?? string.Empty;
        var first = User.FindFirstValue("FirstName") ?? string.Empty;
        var last = User.FindFirstValue("LastName") ?? string.Empty;
        var fullName = $"{first} {last}".Trim();
        var displayName = !string.IsNullOrWhiteSpace(fullName)
            ? fullName
            : User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.Email) ?? userId;
        var email = User.FindFirstValue(ClaimTypes.Email);
        var tenantRaw = User.FindFirst("TenantId")?.Value;
        Guid? tenantId = Guid.TryParse(tenantRaw, out var tid) ? tid : null;
        var roles = User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        var isSystemAdmin = roles.Any(r => string.Equals(r, AppRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase));

        return new PermissionActorContext(userId, displayName, email, tenantId, isSystemAdmin, roles);
    }
}

