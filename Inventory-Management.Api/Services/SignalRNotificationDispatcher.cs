using Inventory_Management.Api.Hubs;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Services;
using Microsoft.AspNetCore.SignalR;

namespace Inventory_Management.Api.Services;

public class SignalRNotificationDispatcher : INotificationDispatcher
{
    private readonly IHubContext<NotificationHub, INotificationClient> _hubContext;
    private readonly ILogger<SignalRNotificationDispatcher> _logger;

    public SignalRNotificationDispatcher(
        IHubContext<NotificationHub, INotificationClient> hubContext,
        ILogger<SignalRNotificationDispatcher> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task SendToUserAsync(string userId, NotificationDto notification, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        try
        {
            var group = ResolveUserGroup(notification.TenantId, userId);
            await _hubContext.Clients.Group(group).ReceiveNotification(notification);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to dispatch SignalR notification {NotificationId} to user {UserId} (tenant {TenantId}).",
                notification.Id,
                userId,
                notification.TenantId);
        }
    }

    public async Task NotifyReadAsync(string userId, Guid? tenantId, Guid notificationId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        try
        {
            var group = ResolveUserGroup(tenantId, userId);
            await _hubContext.Clients.Group(group).NotificationRead(notificationId);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to dispatch SignalR NotificationRead for {NotificationId} to {UserId}.", notificationId, userId);
        }
    }

    public async Task NotifyAllReadAsync(string userId, Guid? tenantId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        try
        {
            var group = ResolveUserGroup(tenantId, userId);
            await _hubContext.Clients.Group(group).AllNotificationsRead();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to dispatch SignalR AllNotificationsRead to {UserId}.", userId);
        }
    }

    public async Task NotifyDeletedAsync(string userId, Guid? tenantId, Guid notificationId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        try
        {
            var group = ResolveUserGroup(tenantId, userId);
            await _hubContext.Clients.Group(group).NotificationDeleted(notificationId);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to dispatch SignalR NotificationDeleted for {NotificationId} to {UserId}.", notificationId, userId);
        }
    }

    private static string ResolveUserGroup(Guid? tenantId, string userId) =>
        tenantId.HasValue
            ? NotificationHubGroups.User(tenantId.Value, userId)
            : NotificationHubGroups.SystemUser(userId);
}
