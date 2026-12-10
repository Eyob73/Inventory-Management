using Inventory_Management.Application.DTOs.Notification;

namespace Inventory_Management.Application.Interfaces.Services;

public interface INotificationDispatcher
{
    Task SendToUserAsync(string userId, NotificationDto notification, CancellationToken cancellationToken = default);

    Task NotifyReadAsync(string userId, Guid? tenantId, Guid notificationId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task NotifyAllReadAsync(string userId, Guid? tenantId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task NotifyDeletedAsync(string userId, Guid? tenantId, Guid notificationId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
