using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace Inventory_Management.Api.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _notificationService;

    public NotificationsController(INotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    private string GetUserId()
    {
        return User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new UnauthorizedAccessException("User ID not found in claims.");
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<NotificationDto>>> GetNotifications(CancellationToken cancellationToken)
    {
        var notifications = await _notificationService.GetUserNotificationsAsync(GetUserId(), cancellationToken);
        return Ok(notifications);
    }

    [HttpGet("since")]
    public async Task<ActionResult<IEnumerable<NotificationDto>>> GetNotificationsSince(
        [FromQuery] DateTime after,
        [FromQuery] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var notifications = await _notificationService.GetUserNotificationsSinceAsync(
            GetUserId(),
            after,
            limit,
            cancellationToken);
        return Ok(notifications);
    }

    [HttpGet("paged")]
    public async Task<ActionResult<PagedResponse<NotificationDto>>> GetPagedNotifications(
        [FromQuery] int page = 1,
        [FromQuery] int? pageIndex = null,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool? read = null,
        [FromQuery] string? type = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTime? since = null,
        CancellationToken cancellationToken = default)
    {
        var effectivePage = pageIndex ?? page;
        var result = await _notificationService.GetUserNotificationsPagedAsync(
            GetUserId(),
            effectivePage,
            pageSize,
            read,
            type,
            search,
            since,
            cancellationToken);
        return Ok(result);
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<int>> GetUnreadCount(CancellationToken cancellationToken)
    {
        var count = await _notificationService.GetUnreadCountAsync(GetUserId(), cancellationToken);
        return Ok(count);
    }

    [HttpPut("{id}/read")]
    public async Task<IActionResult> MarkAsRead(Guid id, CancellationToken cancellationToken)
    {
        await _notificationService.MarkAsReadAsync(GetUserId(), id, cancellationToken);
        return NoContent();
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken cancellationToken)
    {
        await _notificationService.MarkAllAsReadAsync(GetUserId(), cancellationToken);
        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteNotification(Guid id, CancellationToken cancellationToken)
    {
        await _notificationService.DeleteAsync(GetUserId(), id, cancellationToken);
        return NoContent();
    }

    [HttpPost("announcements")]
    [Authorize(Roles = "Admin,SystemAdmin")]
    public async Task<ActionResult<object>> SendAnnouncement(
        [FromBody] CreateAnnouncementDto dto,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var isSystemAdmin = User.IsInRole("SystemAdmin");
            Guid? claimTenantId = Guid.TryParse(User.FindFirst("TenantId")?.Value, out var tid) ? tid : null;
            var sentCount = await _notificationService.SendAnnouncementAsync(
                GetUserId(),
                isSystemAdmin,
                isSystemAdmin ? dto.TenantId : claimTenantId,
                dto,
                cancellationToken);
            return Ok(new { sentCount });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { detail = ex.Message });
        }
    }
}
