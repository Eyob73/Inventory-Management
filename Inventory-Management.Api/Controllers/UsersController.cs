using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.User;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace Inventory_Management.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[Tags("Users")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status500InternalServerError)]
public class UsersController : ControllerBase
{
    private readonly IUserService _userService;

    public UsersController(IUserService userService)
    {
        _userService = userService;
    }

    [HttpGet]
    [RequirePermission(Permissions.Users.View)]
    [EndpointSummary("Retrieve all users")]
    [EndpointDescription("Fetches a complete list of users registered in the system or tenant.")]
    [ProducesResponseType(typeof(IEnumerable<UserDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<UserDto>>> GetAll(CancellationToken cancellationToken = default)
    {
        var users = await _userService.GetAllAsync(cancellationToken);
        return Ok(users);
    }

    [HttpGet("paged")]
    [RequirePermission(Permissions.Users.View)]
    [EndpointSummary("Retrieve users with pagination")]
    [EndpointDescription("Fetches a paginated list of users with optional search filtering.")]
    [ProducesResponseType(typeof(PagedResponse<UserDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] string? tenantId = null,
        [FromQuery] string? orderBy = null,
        [FromQuery] bool descending = false,
        CancellationToken cancellationToken = default)
    {
        var result = await _userService.GetPagedAsync(page, pageSize, search, tenantId, orderBy, descending, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id}")]
    [RequirePermission(Permissions.Users.View)]
    [EndpointSummary("Retrieve a user by ID")]
    [EndpointDescription("Fetches detailed user profile and assigned roles by user ID.")]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> GetById(string id, CancellationToken cancellationToken = default)
    {
        var user = await _userService.GetByIdAsync(id, cancellationToken);
        if (user == null)
            return NotFound(new { detail = "User not found." });

        return Ok(user);
    }

    [HttpPost]
    [RequirePermission(Permissions.Users.Create)]
    [EndpointSummary("Create a new user")]
    [EndpointDescription("Registers a new user account with initial role and tenant association.")]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<UserDto>> Create([FromBody] CreateUserDto dto, CancellationToken cancellationToken = default)
    {
        var (success, user, errors) = await _userService.CreateAsync(dto, cancellationToken);
        if (!success)
            return BadRequest(new { errors });

        return CreatedAtAction(nameof(GetById), new { id = user!.Id }, user);
    }

    [HttpGet("me")]
    [EndpointSummary("Retrieve current user profile")]
    [EndpointDescription("Fetches detailed user profile for the currently authenticated user.")]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> GetMe(CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var user = await _userService.GetByIdAsync(userId, cancellationToken);
        if (user == null)
            return NotFound(new { detail = "User not found." });

        return Ok(user);
    }

    [HttpPut("me/preferences")]
    [EndpointSummary("Update current user preferences")]
    [EndpointDescription("Updates user preferences such as preferred language for the currently authenticated user.")]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> UpdatePreferences([FromBody] UpdateUserPreferencesDto dto, CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var (success, user, errors) = await _userService.UpdatePreferencesAsync(userId, dto, cancellationToken);
        if (!success)
        {
            if (errors?.Contains("User not found.") == true)
                return NotFound(new { detail = "User not found." });

            return BadRequest(new { errors });
        }

        return Ok(user);
    }

    [HttpPut("{id}")]
    [RequirePermission(Permissions.Users.Edit)]
    [EndpointSummary("Update an existing user")]
    [EndpointDescription("Updates user profile details, tenant assignment, or assigned roles.")]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> Update(
        string id,
        [FromBody] UpdateUserDto dto,
        [FromServices] IPermissionService permissionService,
        CancellationToken cancellationToken = default)
    {
        // Enforce dedicated roles.assign permission when modifying a user's role
        if (!string.IsNullOrWhiteSpace(dto.Role))
        {
            var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var existing = await _userService.GetByIdAsync(id, cancellationToken);
            if (existing != null && !existing.Roles.Any(r => string.Equals(r, dto.Role.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                if (string.IsNullOrEmpty(actorId) || !await permissionService.HasPermissionAsync(actorId, Permissions.Users.AssignRoles, cancellationToken))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { detail = "You do not have permission to assign roles." });
                }
            }
        }

        var (success, user, errors) = await _userService.UpdateAsync(id, dto, cancellationToken);
        if (!success)
        {
            if (errors?.Contains("User not found.") == true)
                return NotFound(new { detail = "User not found." });

            return BadRequest(new { errors });
        }

        return Ok(user);
    }

    [HttpDelete("{id}")]
    [RequirePermission(Permissions.Users.Delete)]
    [EndpointSummary("Delete a user account")]
    [EndpointDescription("Removes a user account permanently from the system.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken = default)
    {
        var (success, errors) = await _userService.DeleteAsync(id, cancellationToken);
        if (!success)
        {
            if (errors?.Contains("User not found.") == true)
                return NotFound(new { detail = "User not found." });

            return BadRequest(new { errors });
        }

        return NoContent();
    }

    [HttpPost("{id}/toggle-lock")]
    [RequirePermission(Permissions.Users.Deactivate)]
    [EndpointSummary("Toggle user lockout status")]
    [EndpointDescription("Locks or unlocks a user account to grant or revoke system access.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ToggleLock(string id, CancellationToken cancellationToken = default)
    {
        var (success, isLockedOut, errors) = await _userService.ToggleLockoutAsync(id, cancellationToken);
        if (!success)
        {
            if (errors?.Contains("User not found.") == true)
                return NotFound(new { detail = "User not found." });

            return BadRequest(new { errors });
        }

        return Ok(new { isLockedOut, message = isLockedOut ? "User account locked." : "User account unlocked." });
    }
}
