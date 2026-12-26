using Inventory_Management.Api.Hubs;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.Interfaces.Services;
using Microsoft.AspNetCore.SignalR;

namespace Inventory_Management.Api.Services;

public class SignalRPermissionChangeNotifier : IPermissionChangeNotifier
{
    private readonly IHubContext<NotificationHub, INotificationClient> _hubContext;
    private readonly ILogger<SignalRPermissionChangeNotifier> _logger;

    public SignalRPermissionChangeNotifier(
        IHubContext<NotificationHub, INotificationClient> hubContext,
        ILogger<SignalRPermissionChangeNotifier> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task NotifyUserPermissionsUpdatedAsync(Guid? tenantId, string userId, CancellationToken cancellationToken = default)
    {
        try
        {
            var group = tenantId.HasValue
                ? NotificationHubGroups.User(tenantId.Value, userId)
                : NotificationHubGroups.SystemUser(userId);

            await _hubContext.Clients.Group(group).PermissionsUpdated(new
            {
                scope = "user",
                userId,
                updatedAt = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to dispatch SignalR PermissionsUpdated event for user {UserId}.", userId);
        }
    }

    public async Task NotifyRolePermissionsUpdatedAsync(Guid? tenantId, string roleName, CancellationToken cancellationToken = default)
    {
        try
        {
            var group = tenantId.HasValue
                ? NotificationHubGroups.TenantRole(tenantId.Value, roleName)
                : NotificationHubGroups.SystemAdminRole();

            await _hubContext.Clients.Group(group).PermissionsUpdated(new
            {
                scope = "role",
                roleName,
                updatedAt = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to dispatch SignalR PermissionsUpdated event for role {RoleName}.", roleName);
        }
    }
}

