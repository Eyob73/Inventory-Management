using System.Security.Claims;
using Inventory_Management.Api.Services;
using Inventory_Management.Application.Common;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Inventory_Management.Infrastructure.Persistence.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Api.Hubs;

/// <summary>
/// Authenticated SignalR hub for real-time tenant-isolated notifications.
/// Group memberships are derived exclusively from validated JWT claims and
/// authoritative database records — clients cannot join arbitrary groups.
/// </summary>
[Authorize]
public class NotificationHub : Hub<INotificationClient>
{
    private readonly UserManager<AppUser> _userManager;
    private readonly AppDbContext _dbContext;
    private readonly INotificationConnectionTracker _tracker;
    private readonly ILogger<NotificationHub> _logger;

    public NotificationHub(
        UserManager<AppUser> userManager,
        AppDbContext dbContext,
        INotificationConnectionTracker tracker,
        ILogger<NotificationHub> logger)
    {
        _userManager = userManager;
        _dbContext = dbContext;
        _tracker = tracker;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim();
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("SignalR connection {ConnectionId} rejected: missing NameIdentifier claim.", Context.ConnectionId);
            Context.Abort();
            return;
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null || await _userManager.IsLockedOutAsync(user))
        {
            _logger.LogWarning("SignalR connection {ConnectionId} rejected for user {UserId}: user missing or locked out.", Context.ConnectionId, userId);
            Context.Abort();
            return;
        }

        var roles = await _userManager.GetRolesAsync(user);
        var isSystemAdmin = roles.Any(r => string.Equals(r, "SystemAdmin", StringComparison.OrdinalIgnoreCase));

        var claimTenantRaw = Context.User?.FindFirst("TenantId")?.Value;
        Guid? claimTenantId = Guid.TryParse(claimTenantRaw, out var parsedClaimTid) ? parsedClaimTid : null;

        if (!user.TenantId.HasValue)
        {
            if (!isSystemAdmin || claimTenantId.HasValue)
            {
                _logger.LogWarning(
                    "SignalR connection {ConnectionId} rejected for user {UserId}: missing valid tenant assignment.",
                    Context.ConnectionId,
                    userId);
                Context.Abort();
                return;
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, NotificationHubGroups.SystemUser(user.Id), Context.ConnectionAborted);
            await Groups.AddToGroupAsync(Context.ConnectionId, NotificationHubGroups.SystemAdminRole(), Context.ConnectionAborted);

            var activeCount = _tracker.AddConnection(Context.ConnectionId, user.Id, null);
            _logger.LogInformation(
                "SignalR SystemAdmin connected: ConnectionId={ConnectionId}, UserId={UserId}, ActiveConnections={ActiveConnections}.",
                Context.ConnectionId,
                user.Id,
                activeCount);

            await base.OnConnectedAsync();
            return;
        }

        if (claimTenantId.HasValue && claimTenantId.Value != user.TenantId.Value)
        {
            _logger.LogWarning(
                "SignalR connection {ConnectionId} rejected for user {UserId}: TenantId claim mismatch ({ClaimTenantId} vs {UserTenantId}).",
                Context.ConnectionId,
                userId,
                claimTenantId,
                user.TenantId);
            Context.Abort();
            return;
        }

        var tenantId = user.TenantId.Value;
        var tenant = await _dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, Context.ConnectionAborted);

        if (tenant == null || !tenant.IsActive || tenant.Status != TenantStatus.Active)
        {
            _logger.LogWarning(
                "SignalR connection {ConnectionId} rejected for user {UserId}: tenant {TenantId} inactive or status={Status}.",
                Context.ConnectionId,
                userId,
                tenantId,
                tenant?.Status);
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, NotificationHubGroups.User(tenantId, user.Id), Context.ConnectionAborted);
        await Groups.AddToGroupAsync(Context.ConnectionId, NotificationHubGroups.Tenant(tenantId), Context.ConnectionAborted);

        foreach (var role in roles)
        {
            if (!string.IsNullOrWhiteSpace(role))
            {
                await Groups.AddToGroupAsync(
                    Context.ConnectionId,
                    NotificationHubGroups.TenantRole(tenantId, role),
                    Context.ConnectionAborted);
            }
        }

        var connectionCount = _tracker.AddConnection(Context.ConnectionId, user.Id, tenantId);
        _logger.LogInformation(
            "SignalR user connected: ConnectionId={ConnectionId}, UserId={UserId}, TenantId={TenantId}, ActiveConnections={ActiveConnections}.",
            Context.ConnectionId,
            user.Id,
            tenantId,
            connectionCount);

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var remaining = _tracker.RemoveConnection(Context.ConnectionId, out var userId, out var tenantId);
        if (exception != null)
        {
            _logger.LogWarning(
                exception,
                "SignalR disconnected with error: ConnectionId={ConnectionId}, UserId={UserId}, TenantId={TenantId}, RemainingConnections={Remaining}.",
                Context.ConnectionId,
                userId,
                tenantId,
                remaining);
        }
        else
        {
            _logger.LogInformation(
                "SignalR disconnected: ConnectionId={ConnectionId}, UserId={UserId}, TenantId={TenantId}, RemainingConnections={Remaining}.",
                Context.ConnectionId,
                userId,
                tenantId,
                remaining);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
