using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

public class NotificationService : INotificationService
{
    private readonly IGenericRepository<Notification> _notificationRepository;
    private readonly INotificationDispatcher _dispatcher;
    private readonly IWebPushService _webPushService;
    private readonly UserManager<AppUser> _userManager;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentTenant? _currentTenant;

    public NotificationService(
        IGenericRepository<Notification> notificationRepository,
        INotificationDispatcher dispatcher,
        IWebPushService webPushService,
        UserManager<AppUser> userManager,
        IUnitOfWork unitOfWork,
        ICurrentTenant? currentTenant = null)
    {
        _notificationRepository = notificationRepository;
        _dispatcher = dispatcher;
        _webPushService = webPushService;
        _userManager = userManager;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
    }

    public async Task SendToUserAsync(string userId, NotificationDto dto, CancellationToken cancellationToken = default)
    {
        var createdAt = DateTime.UtcNow;
        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = dto.Title,
            Message = dto.Message,
            Type = dto.Type,
            IsRead = false,
            RelatedEntityId = dto.RelatedEntityId,
            RelatedEntityType = dto.RelatedEntityType,
            ActionUrl = dto.Link,
            CreatedAt = createdAt
        };

        await _notificationRepository.AddAsync(notification);
        await _unitOfWork.SaveChangesAsync();

        dto.Id = notification.Id;
        dto.TenantId = notification.TenantId ?? _currentTenant?.TenantId ?? dto.TenantId;
        dto.UserId = notification.UserId;
        dto.Timestamp = DateTime.SpecifyKind(notification.CreatedAt, DateTimeKind.Utc);
        dto.Read = false;

        // Send via SignalR (online users)
        await _dispatcher.SendToUserAsync(userId, dto, cancellationToken);
        
        // Send via WebPush (offline/background users)
        await _webPushService.SendPushNotificationAsync(userId, dto, cancellationToken);
    }

    public async Task SendToRolesAsync(IEnumerable<string> roles, NotificationDto dto, CancellationToken cancellationToken = default)
    {
        var users = new HashSet<AppUser>();
        foreach (var role in roles)
        {
            var roleUsers = await _userManager.GetUsersInRoleAsync(role);
            foreach (var u in roleUsers)
            {
                if (_currentTenant?.TenantId != null && u.TenantId != _currentTenant.TenantId)
                {
                    continue;
                }
                users.Add(u);
            }
        }

        foreach (var user in users)
        {
            await SendToUserAsync(user.Id, dto, cancellationToken);
        }
    }

    public async Task<IEnumerable<NotificationDto>> GetUserNotificationsAsync(string userId, CancellationToken cancellationToken = default)
    {
        var notifications = await _notificationRepository.Query()
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(50) // Limit for performance
            .ToListAsync(cancellationToken);

        return notifications.Select(MapToDto);
    }

    public async Task<PagedResponse<NotificationDto>> GetUserNotificationsPagedAsync(
        string userId,
        int page = 1,
        int pageSize = 20,
        bool? read = null,
        string? type = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);

        var query = _notificationRepository.Query()
            .AsNoTracking()
            .Where(n => n.UserId == userId);

        if (read.HasValue)
        {
            query = query.Where(n => n.IsRead == read.Value);
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            var normalizedType = type.Trim().ToLower();
            query = query.Where(n => n.Type.ToLower() == normalizedType);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(n =>
                n.Title.ToLower().Contains(term) ||
                n.Message.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var notifications = await query
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);

        return new PagedResponse<NotificationDto>
        {
            Items = notifications.Select(MapToDto).ToList(),
            TotalCount = totalCount,
            Page = safePage,
            PageSize = safePageSize
        };
    }

    public async Task<int> GetUnreadCountAsync(string userId, CancellationToken cancellationToken = default)
    {
        return await _notificationRepository.Query()
            .AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);
    }

    public async Task MarkAsReadAsync(string userId, Guid notificationId, CancellationToken cancellationToken = default)
    {
        var notification = await _notificationRepository.GetByIdAsync(notificationId);
        if (notification != null && notification.UserId == userId && !notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAt = DateTime.UtcNow;
            await _notificationRepository.UpdateAsync(notification);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task MarkAllAsReadAsync(string userId, CancellationToken cancellationToken = default)
    {
        var unreadNotifications = await _notificationRepository.Query()
            .Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync(cancellationToken);

        if (unreadNotifications.Any())
        {
            var now = DateTime.UtcNow;
            foreach (var notification in unreadNotifications)
            {
                notification.IsRead = true;
                notification.ReadAt = now;
                await _notificationRepository.UpdateAsync(notification);
            }
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task DeleteAsync(string userId, Guid notificationId, CancellationToken cancellationToken = default)
    {
        var notification = await _notificationRepository.GetByIdAsync(notificationId);
        if (notification != null && notification.UserId == userId)
        {
            await _notificationRepository.DeleteAsync(notification.Id);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    private static NotificationDto MapToDto(Notification n) => new()
    {
        Id = n.Id,
        TenantId = n.TenantId,
        UserId = n.UserId,
        Title = n.Title,
        Message = n.Message,
        Type = n.Type,
        Read = n.IsRead,
        RelatedEntityId = n.RelatedEntityId,
        RelatedEntityType = n.RelatedEntityType,
        Link = n.ActionUrl,
        Icon = GetIconForType(n.Type),
        Timestamp = DateTime.SpecifyKind(n.CreatedAt, DateTimeKind.Utc)
    };

    private static string GetIconForType(string type) => type.ToLower() switch
    {
        "warning" => "warning",
        "lowstock" => "warning",
        "outofstock" => "error",
        "danger" => "error",
        "info" => "info",
        "success" => "check_circle",
        "newsale" => "shopping_cart",
        "purchase" => "local_shipping",
        "product" => "inventory_2",
        "system" => "settings",
        _ => "notifications"
    };
}
