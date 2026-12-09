using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Notification;

namespace Inventory_Management.Application.Interfaces.Services;

public interface INotificationService
{
    Task SendToUserAsync(string userId, NotificationDto notification, CancellationToken cancellationToken = default);
    Task SendToRolesAsync(IEnumerable<string> roles, NotificationDto notification, CancellationToken cancellationToken = default);

    Task<IEnumerable<NotificationDto>> GetUserNotificationsAsync(string userId, CancellationToken cancellationToken = default);
    Task<IEnumerable<NotificationDto>> GetUserNotificationsSinceAsync(
        string userId,
        DateTime afterUtc,
        int limit = 100,
        CancellationToken cancellationToken = default);
    Task<PagedResponse<NotificationDto>> GetUserNotificationsPagedAsync(
        string userId,
        int page = 1,
        int pageSize = 20,
        bool? read = null,
        string? type = null,
        string? search = null,
        DateTime? sinceUtc = null,
        CancellationToken cancellationToken = default);
    Task<int> GetUnreadCountAsync(string userId, CancellationToken cancellationToken = default);
    Task MarkAsReadAsync(string userId, Guid notificationId, CancellationToken cancellationToken = default);
    Task MarkAllAsReadAsync(string userId, CancellationToken cancellationToken = default);
    Task DeleteAsync(string userId, Guid notificationId, CancellationToken cancellationToken = default);
    Task<int> SendAnnouncementAsync(
        string senderUserId,
        bool isSystemAdmin,
        Guid? targetTenantId,
        CreateAnnouncementDto dto,
        CancellationToken cancellationToken = default);
}
