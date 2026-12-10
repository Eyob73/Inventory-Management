using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Inventory_Management.Application.Services;

public class NotificationService : INotificationService
{
    private readonly IGenericRepository<Notification> _notificationRepository;
    private readonly INotificationDispatcher _dispatcher;
    private readonly IWebPushService _webPushService;
    private readonly UserManager<AppUser> _userManager;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentTenant? _currentTenant;
    private readonly ILogger<NotificationService>? _logger;

    public NotificationService(
        IGenericRepository<Notification> notificationRepository,
        INotificationDispatcher dispatcher,
        IWebPushService webPushService,
        UserManager<AppUser> userManager,
        IUnitOfWork unitOfWork,
        ICurrentTenant? currentTenant = null,
        ILogger<NotificationService>? logger = null)
    {
        _notificationRepository = notificationRepository;
        _dispatcher = dispatcher;
        _webPushService = webPushService;
        _userManager = userManager;
        _unitOfWork = unitOfWork;
        _currentTenant = currentTenant;
        _logger = logger;
    }

    public async Task SendToUserAsync(string userId, NotificationDto dto, CancellationToken cancellationToken = default)
    {
        var normalizedUserId = userId?.Trim();
        if (string.IsNullOrEmpty(normalizedUserId))
        {
            return;
        }

        var effectiveTenantId = _currentTenant?.TenantId ?? dto.TenantId;
        var targetUser = await _userManager.FindByIdAsync(normalizedUserId);
        if (targetUser != null)
        {
            if (effectiveTenantId.HasValue && targetUser.TenantId != effectiveTenantId.Value)
            {
                throw new UnauthorizedAccessException(
                    $"Cannot deliver notification across tenant boundary (target user {normalizedUserId} does not belong to tenant {effectiveTenantId}).");
            }
            if (!effectiveTenantId.HasValue && targetUser.TenantId.HasValue)
            {
                effectiveTenantId = targetUser.TenantId;
            }
        }

        var createdAt = DateTime.UtcNow;
        var resolvedType = string.IsNullOrWhiteSpace(dto.Type) ? "info" : dto.Type.Trim();
        var resolvedIcon = string.IsNullOrWhiteSpace(dto.Icon) || dto.Icon == "notifications"
            ? GetIconForType(resolvedType, dto.RelatedEntityType)
            : dto.Icon;

        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId,
            UserId = normalizedUserId,
            Title = dto.Title,
            Message = dto.Message,
            Type = resolvedType,
            IsRead = false,
            RelatedEntityId = dto.RelatedEntityId,
            RelatedEntityType = dto.RelatedEntityType,
            ActionUrl = dto.Link,
            CreatedAt = createdAt
        };

        await _notificationRepository.AddAsync(notification);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var finalTenantId = notification.TenantId ?? effectiveTenantId;
        var finalTimestamp = DateTime.SpecifyKind(notification.CreatedAt, DateTimeKind.Utc);

        dto.Id = notification.Id;
        dto.TenantId = finalTenantId;
        dto.UserId = notification.UserId;
        dto.Type = resolvedType;
        dto.Icon = resolvedIcon;
        dto.Timestamp = finalTimestamp;
        dto.Read = false;

        var payload = new NotificationDto
        {
            Id = notification.Id,
            TenantId = finalTenantId,
            UserId = notification.UserId,
            Title = notification.Title,
            Message = notification.Message,
            Type = resolvedType,
            Read = false,
            RelatedEntityId = notification.RelatedEntityId,
            RelatedEntityType = notification.RelatedEntityType,
            Link = notification.ActionUrl,
            Icon = resolvedIcon,
            Timestamp = finalTimestamp
        };

        try
        {
            await _dispatcher.SendToUserAsync(normalizedUserId, payload, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "SignalR dispatch failed for notification {NotificationId} to user {UserId}.", notification.Id, normalizedUserId);
        }

        try
        {
            await _webPushService.SendPushNotificationAsync(normalizedUserId, payload, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "WebPush dispatch failed for notification {NotificationId} to user {UserId}.", notification.Id, normalizedUserId);
        }
    }

    public async Task SendToRolesAsync(IEnumerable<string> roles, NotificationDto dto, CancellationToken cancellationToken = default)
    {
        var effectiveTenantId = _currentTenant?.TenantId ?? dto.TenantId;
        var usersById = new Dictionary<string, AppUser>(StringComparer.Ordinal);

        foreach (var role in roles)
        {
            if (string.IsNullOrWhiteSpace(role))
                continue;

            var normalizedRole = role.Trim();
            var isSystemAdminRole = string.Equals(normalizedRole, "SystemAdmin", StringComparison.OrdinalIgnoreCase);

            // Prevent accidental cross-tenant broadcasts when no tenant context is bound
            if (!effectiveTenantId.HasValue && !isSystemAdminRole)
            {
                _logger?.LogWarning(
                    "Skipped SendToRolesAsync for tenant role '{Role}' because no TenantId is scoped.",
                    normalizedRole);
                continue;
            }

            var roleUsers = await _userManager.GetUsersInRoleAsync(normalizedRole);
            foreach (var u in roleUsers)
            {
                if (effectiveTenantId.HasValue)
                {
                    if (u.TenantId != effectiveTenantId.Value)
                        continue;
                }
                else if (isSystemAdminRole && u.TenantId.HasValue)
                {
                    continue;
                }

                if (await _userManager.IsLockedOutAsync(u))
                    continue;

                usersById.TryAdd(u.Id, u);
            }
        }

        foreach (var user in usersById.Values)
        {
            try
            {
                var perUserDto = CloneDto(dto, effectiveTenantId);
                await SendToUserAsync(user.Id, perUserDto, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(
                    ex,
                    "Failed delivering role notification '{Title}' to user {UserId} (tenant {TenantId}).",
                    dto.Title,
                    user.Id,
                    effectiveTenantId);
            }
        }
    }

    public async Task<IEnumerable<NotificationDto>> GetUserNotificationsAsync(string userId, CancellationToken cancellationToken = default)
    {
        var query = ScopedUserQuery(userId);
        var notifications = await query
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(50)
            .ToListAsync(cancellationToken);

        return notifications.Select(MapToDto);
    }

    public async Task<IEnumerable<NotificationDto>> GetUserNotificationsSinceAsync(
        string userId,
        DateTime afterUtc,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var normalizedAfter = afterUtc.Kind == DateTimeKind.Utc
            ? afterUtc
            : DateTime.SpecifyKind(afterUtc, DateTimeKind.Utc);
        var safeLimit = Math.Clamp(limit <= 0 ? 100 : limit, 1, 200);

        var notifications = await ScopedUserQuery(userId)
            .Where(n => n.CreatedAt >= normalizedAfter)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(safeLimit)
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
        DateTime? sinceUtc = null,
        CancellationToken cancellationToken = default)
    {
        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);

        var query = ScopedUserQuery(userId);

        if (sinceUtc.HasValue)
        {
            var normalizedSince = sinceUtc.Value.Kind == DateTimeKind.Utc
                ? sinceUtc.Value
                : DateTime.SpecifyKind(sinceUtc.Value, DateTimeKind.Utc);
            query = query.Where(n => n.CreatedAt >= normalizedSince);
        }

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
        return await ScopedUserQuery(userId)
            .CountAsync(n => !n.IsRead, cancellationToken);
    }

    public async Task MarkAsReadAsync(string userId, Guid notificationId, CancellationToken cancellationToken = default)
    {
        var notification = await _notificationRepository.GetByIdAsync(notificationId);
        if (notification != null &&
            notification.UserId == userId &&
            (_currentTenant?.TenantId == null || notification.TenantId == _currentTenant.TenantId))
        {
            if (!notification.IsRead)
            {
                notification.IsRead = true;
                notification.ReadAt = DateTime.UtcNow;
                await _notificationRepository.UpdateAsync(notification);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await _dispatcher.NotifyReadAsync(userId, notification.TenantId ?? _currentTenant?.TenantId, notificationId, cancellationToken);
        }
    }

    public async Task MarkAllAsReadAsync(string userId, CancellationToken cancellationToken = default)
    {
        var query = _notificationRepository.Query()
            .Where(n => n.UserId == userId && !n.IsRead);

        if (_currentTenant?.TenantId != null)
        {
            query = query.Where(n => n.TenantId == _currentTenant.TenantId);
        }

        var unreadNotifications = await query.ToListAsync(cancellationToken);

        if (unreadNotifications.Any())
        {
            var now = DateTime.UtcNow;
            foreach (var notification in unreadNotifications)
            {
                notification.IsRead = true;
                notification.ReadAt = now;
                await _notificationRepository.UpdateAsync(notification);
            }
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        await _dispatcher.NotifyAllReadAsync(userId, _currentTenant?.TenantId, cancellationToken);
    }

    public async Task DeleteAsync(string userId, Guid notificationId, CancellationToken cancellationToken = default)
    {
        var notification = await _notificationRepository.GetByIdAsync(notificationId);
        if (notification != null &&
            notification.UserId == userId &&
            (_currentTenant?.TenantId == null || notification.TenantId == _currentTenant.TenantId))
        {
            var tenantId = notification.TenantId ?? _currentTenant?.TenantId;
            await _notificationRepository.DeleteAsync(notification.Id);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _dispatcher.NotifyDeletedAsync(userId, tenantId, notificationId, cancellationToken);
        }
    }

    public async Task<int> SendAnnouncementAsync(
        string senderUserId,
        bool isSystemAdmin,
        Guid? targetTenantId,
        CreateAnnouncementDto dto,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(dto.Title))
            throw new ArgumentException("Announcement title is required.", nameof(dto));
        if (string.IsNullOrWhiteSpace(dto.Message))
            throw new ArgumentException("Announcement message is required.", nameof(dto));

        Guid? effectiveTenantId;
        if (isSystemAdmin)
        {
            effectiveTenantId = targetTenantId ?? dto.TenantId;
        }
        else
        {
            if (!_currentTenant?.TenantId.HasValue ?? true)
                throw new UnauthorizedAccessException("A valid tenant context is required to send announcements.");
            if (dto.TenantId.HasValue && dto.TenantId.Value != _currentTenant!.TenantId!.Value)
                throw new UnauthorizedAccessException("Cannot send announcements to another tenant.");
            effectiveTenantId = _currentTenant!.TenantId!.Value;
        }

        var recipients = new Dictionary<string, AppUser>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(dto.TargetRole))
        {
            var roleName = dto.TargetRole.Trim();
            if (!isSystemAdmin && string.Equals(roleName, "SystemAdmin", StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Cannot target SystemAdmin role.");

            var roleUsers = await _userManager.GetUsersInRoleAsync(roleName);
            foreach (var u in roleUsers)
            {
                if (effectiveTenantId.HasValue && u.TenantId != effectiveTenantId.Value)
                    continue;
                if (!effectiveTenantId.HasValue && u.TenantId.HasValue)
                    continue;
                if (await _userManager.IsLockedOutAsync(u))
                    continue;
                recipients.TryAdd(u.Id, u);
            }
        }
        else if (effectiveTenantId.HasValue)
        {
            var tenantUsers = await _userManager.Users
                .Where(u => u.TenantId == effectiveTenantId.Value)
                .ToListAsync(cancellationToken);
            foreach (var u in tenantUsers)
            {
                if (await _userManager.IsLockedOutAsync(u))
                    continue;
                recipients.TryAdd(u.Id, u);
            }
        }
        else if (isSystemAdmin)
        {
            var admins = await _userManager.GetUsersInRoleAsync("Admin");
            foreach (var u in admins)
            {
                if (await _userManager.IsLockedOutAsync(u))
                    continue;
                recipients.TryAdd(u.Id, u);
            }
        }

        var sentCount = 0;
        foreach (var recipient in recipients.Values)
        {
            try
            {
                await SendToUserAsync(
                    recipient.Id,
                    new NotificationDto
                    {
                        TenantId = recipient.TenantId ?? effectiveTenantId,
                        Title = dto.Title.Trim(),
                        Message = dto.Message.Trim(),
                        Type = string.IsNullOrWhiteSpace(dto.Type) ? "info" : dto.Type.Trim(),
                        Icon = "campaign",
                        RelatedEntityType = "System",
                        Link = string.IsNullOrWhiteSpace(dto.Link) ? "/notifications" : dto.Link.Trim(),
                    },
                    cancellationToken);
                sentCount++;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to send announcement to recipient {UserId}.", recipient.Id);
            }
        }

        return sentCount;
    }

    private IQueryable<Notification> ScopedUserQuery(string userId)
    {
        var query = _notificationRepository.Query()
            .AsNoTracking()
            .Where(n => n.UserId == userId);

        if (_currentTenant?.TenantId != null)
        {
            query = query.Where(n => n.TenantId == _currentTenant.TenantId);
        }

        return query;
    }

    private static NotificationDto CloneDto(NotificationDto source, Guid? tenantId) => new()
    {
        TenantId = tenantId ?? source.TenantId,
        Title = source.Title,
        Message = source.Message,
        Type = source.Type,
        RelatedEntityId = source.RelatedEntityId,
        RelatedEntityType = source.RelatedEntityType,
        Link = source.Link,
        Icon = source.Icon
    };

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
        Icon = GetIconForType(n.Type, n.RelatedEntityType),
        Timestamp = DateTime.SpecifyKind(n.CreatedAt, DateTimeKind.Utc)
    };

    private static string GetIconForType(string type, string? entityType = null)
    {
        var normalizedType = (type ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedType is "warning" or "lowstock") return "warning";
        if (normalizedType is "outofstock" or "danger" or "error") return "error";

        var normalizedEntity = (entityType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedEntity == "sale") return "receipt";
        if (normalizedEntity == "purchase") return "local_shipping";
        if (normalizedEntity == "product") return "inventory_2";
        if (normalizedEntity is "bottleinventory" or "bottletransaction" or "customer") return "liquor";
        if (normalizedEntity == "account") return "manage_accounts";
        if (normalizedEntity == "system") return "settings";

        return normalizedType switch
        {
            "info" => "info",
            "success" => "check_circle",
            "newsale" => "shopping_cart",
            "purchase" => "local_shipping",
            "product" => "inventory_2",
            "system" => "settings",
            _ => "notifications"
        };
    }
}
