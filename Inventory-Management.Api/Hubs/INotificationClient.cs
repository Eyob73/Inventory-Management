using Inventory_Management.Application.DTOs.Notification;

namespace Inventory_Management.Api.Hubs;

public interface INotificationClient
{
    Task ReceiveNotification(NotificationDto notification);
    Task NotificationRead(Guid notificationId);
    Task AllNotificationsRead();
    Task NotificationDeleted(Guid notificationId);
    Task PermissionsUpdated(object payload);
}
