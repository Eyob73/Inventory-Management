using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Inventory_Management.Application.Common;

/// <summary>
/// Safely dispatches real-time notifications via the background task queue when
/// available, or inline in a fault-isolated block, so notification errors never
/// interrupt business transactions.
/// </summary>
public static class NotificationDispatchHelper
{
    public static async Task TryQueueRolesNotificationAsync(
        IBackgroundTaskQueue? taskQueue,
        INotificationService? notificationService,
        Guid? tenantId,
        IEnumerable<string> roles,
        NotificationDto dto,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var roleList = roles.Where(r => !string.IsNullOrWhiteSpace(r)).ToArray();
        if (roleList.Length == 0)
            return;

        if (taskQueue != null)
        {
            try
            {
                await taskQueue.QueueBackgroundWorkItemAsync(tenantId, async (sp, ct) =>
                {
                    var ns = sp.GetRequiredService<INotificationService>();
                    await ns.SendToRolesAsync(roleList, dto, ct);
                });
                return;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to enqueue role notification '{Title}'.", dto.Title);
            }
        }

        if (notificationService != null)
        {
            try
            {
                if (tenantId.HasValue && !dto.TenantId.HasValue)
                    dto.TenantId = tenantId;
                await notificationService.SendToRolesAsync(roleList, dto, cancellationToken);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to send role notification '{Title}'.", dto.Title);
            }
        }
    }

    public static async Task TryQueueUserNotificationAsync(
        IBackgroundTaskQueue? taskQueue,
        INotificationService? notificationService,
        Guid? tenantId,
        string? userId,
        NotificationDto dto,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedUserId = userId?.Trim();
        if (string.IsNullOrEmpty(normalizedUserId))
            return;

        if (taskQueue != null)
        {
            try
            {
                await taskQueue.QueueBackgroundWorkItemAsync(tenantId, async (sp, ct) =>
                {
                    var ns = sp.GetRequiredService<INotificationService>();
                    await ns.SendToUserAsync(normalizedUserId, dto, ct);
                });
                return;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to enqueue user notification '{Title}' for {UserId}.", dto.Title, normalizedUserId);
            }
        }

        if (notificationService != null)
        {
            try
            {
                if (tenantId.HasValue && !dto.TenantId.HasValue)
                    dto.TenantId = tenantId;
                await notificationService.SendToUserAsync(normalizedUserId, dto, cancellationToken);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to send user notification '{Title}' for {UserId}.", dto.Title, normalizedUserId);
            }
        }
    }

    /// <summary>
    /// Notifies all users in the specified tenant roles plus an optional specific user
    /// (such as the sale's cashier) without delivering duplicates if the user already holds one of the roles.
    /// </summary>
    public static async Task TryQueueRolesAndUserNotificationAsync(
        IBackgroundTaskQueue? taskQueue,
        INotificationService? notificationService,
        Guid? tenantId,
        IEnumerable<string> roles,
        string? extraUserId,
        NotificationDto dto,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var roleList = roles.Where(r => !string.IsNullOrWhiteSpace(r)).ToArray();
        var normalizedExtra = extraUserId?.Trim();

        if (taskQueue != null)
        {
            try
            {
                await taskQueue.QueueBackgroundWorkItemAsync(tenantId, async (sp, ct) =>
                {
                    var ns = sp.GetRequiredService<INotificationService>();
                    if (roleList.Length > 0)
                    {
                        await ns.SendToRolesAsync(roleList, dto, ct);
                    }
                    if (!string.IsNullOrEmpty(normalizedExtra))
                    {
                        var userManager = sp.GetService<Microsoft.AspNetCore.Identity.UserManager<Domain.Entities.AppUser>>();
                        var alreadyNotified = false;
                        if (userManager != null)
                        {
                            var user = await userManager.FindByIdAsync(normalizedExtra);
                            if (user == null || (tenantId.HasValue && user.TenantId != tenantId.Value) || await userManager.IsLockedOutAsync(user))
                            {
                                alreadyNotified = true;
                            }
                            else
                            {
                                var userRoles = await userManager.GetRolesAsync(user);
                                alreadyNotified = userRoles.Any(ur => roleList.Any(r => string.Equals(r, ur, StringComparison.OrdinalIgnoreCase)));
                            }
                        }
                        if (!alreadyNotified)
                        {
                            await ns.SendToUserAsync(normalizedExtra, new NotificationDto
                            {
                                TenantId = tenantId ?? dto.TenantId,
                                Title = dto.Title,
                                Message = dto.Message,
                                Type = dto.Type,
                                RelatedEntityId = dto.RelatedEntityId,
                                RelatedEntityType = dto.RelatedEntityType,
                                Link = dto.Link,
                                Icon = dto.Icon,
                            }, ct);
                        }
                    }
                });
                return;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to enqueue roles+user notification '{Title}'.", dto.Title);
            }
        }

        await TryQueueRolesNotificationAsync(taskQueue, notificationService, tenantId, roleList, dto, logger, cancellationToken);
    }
}
