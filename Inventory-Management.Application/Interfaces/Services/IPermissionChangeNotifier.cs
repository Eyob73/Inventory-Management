namespace Inventory_Management.Application.Interfaces.Services;

public interface IPermissionChangeNotifier
{
    Task NotifyUserPermissionsUpdatedAsync(Guid? tenantId, string userId, CancellationToken cancellationToken = default);
    Task NotifyRolePermissionsUpdatedAsync(Guid? tenantId, string roleName, CancellationToken cancellationToken = default);
}

