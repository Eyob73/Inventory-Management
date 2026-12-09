using System.Collections.Concurrent;

namespace Inventory_Management.Api.Services;

public interface INotificationConnectionTracker
{
    int AddConnection(string connectionId, string userId, Guid? tenantId);
    int RemoveConnection(string connectionId, out string? userId, out Guid? tenantId);
    int GetUserConnectionCount(Guid? tenantId, string userId);
    int GetTotalConnectionCount();
}

/// <summary>
/// Thread-safe tracker for active SignalR connections per (TenantId, UserId)
/// supporting multi-device/multi-tab diagnostics and connection lifecycle visibility.
/// </summary>
public class NotificationConnectionTracker : INotificationConnectionTracker
{
    private readonly ConcurrentDictionary<string, (string UserId, Guid? TenantId)> _connections = new();
    private readonly ConcurrentDictionary<(Guid? TenantId, string UserId), ConcurrentDictionary<string, byte>> _userConnections = new();

    public int AddConnection(string connectionId, string userId, Guid? tenantId)
    {
        _connections[connectionId] = (userId, tenantId);
        var set = _userConnections.GetOrAdd((tenantId, userId), _ => new ConcurrentDictionary<string, byte>());
        set[connectionId] = 0;
        return set.Count;
    }

    public int RemoveConnection(string connectionId, out string? userId, out Guid? tenantId)
    {
        if (!_connections.TryRemove(connectionId, out var info))
        {
            userId = null;
            tenantId = null;
            return 0;
        }

        userId = info.UserId;
        tenantId = info.TenantId;
        if (_userConnections.TryGetValue((info.TenantId, info.UserId), out var set))
        {
            set.TryRemove(connectionId, out _);
            if (set.IsEmpty)
            {
                _userConnections.TryRemove((info.TenantId, info.UserId), out _);
                return 0;
            }
            return set.Count;
        }
        return 0;
    }

    public int GetUserConnectionCount(Guid? tenantId, string userId) =>
        _userConnections.TryGetValue((tenantId, userId), out var set) ? set.Count : 0;

    public int GetTotalConnectionCount() => _connections.Count;
}

