using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.DTOs.User;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Infrastructure.Services;

public class UserService : IUserService
{
    private readonly UserManager<AppUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly ICurrentTenant? _currentTenant;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;
    private readonly IPermissionService? _permissionService;
    private readonly IPermissionChangeNotifier? _permissionChangeNotifier;

    public UserService(
        UserManager<AppUser> userManager,
        RoleManager<IdentityRole> roleManager,
        ICurrentTenant? currentTenant = null,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null,
        IPermissionService? permissionService = null,
        IPermissionChangeNotifier? permissionChangeNotifier = null)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _currentTenant = currentTenant;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _permissionService = permissionService;
        _permissionChangeNotifier = permissionChangeNotifier;
    }

    public async Task<IEnumerable<UserDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var query = _userManager.Users.AsNoTracking();
        if (_currentTenant?.TenantId != null)
        {
            query = query.Where(u => u.TenantId == _currentTenant.TenantId);
        }
        var users = await query.ToListAsync(cancellationToken);
        var userDtos = new List<UserDto>();

        foreach (var user in users)
        {
            userDtos.Add(await MapToDtoAsync(user));
        }

        return userDtos;
    }

    public async Task<PagedResponse<UserDto>> GetPagedAsync(int page, int pageSize, string? search, string? tenantId, string? orderBy, bool descending, CancellationToken cancellationToken = default)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize < 1 ? 10 : pageSize > 50 ? 50 : pageSize;

        var query = _userManager.Users.AsNoTracking();

        if (_currentTenant?.TenantId != null)
        {
            query = query.Where(u => u.TenantId == _currentTenant.TenantId);
        }
        else if (!string.IsNullOrWhiteSpace(tenantId))
        {
            if (tenantId.ToLower() == "system")
            {
                query = query.Where(u => u.TenantId == null);
            }
            else if (Guid.TryParse(tenantId, out var parsedTenantId))
            {
                query = query.Where(u => u.TenantId == parsedTenantId);
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var lower = search.ToLower();
            query = query.Where(u =>
                (u.FirstName != null && u.FirstName.ToLower().Contains(lower)) ||
                (u.LastName != null && u.LastName.ToLower().Contains(lower)) ||
                (u.Email != null && u.Email.ToLower().Contains(lower)) ||
                (u.UserName != null && u.UserName.ToLower().Contains(lower)));
        }
        
        var sort = orderBy?.ToLower() ?? "name";
        query = sort switch
        {
            "name" => descending ? query.OrderByDescending(u => u.FirstName ?? u.UserName ?? u.Email) : query.OrderBy(u => u.FirstName ?? u.UserName ?? u.Email),
            "email" => descending ? query.OrderByDescending(u => u.Email) : query.OrderBy(u => u.Email),
            _ => descending ? query.OrderByDescending(u => u.FirstName ?? u.UserName ?? u.Email) : query.OrderBy(u => u.FirstName ?? u.UserName ?? u.Email)
        };

        var totalCount = await query.CountAsync(cancellationToken);
        var pagedUsers = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var dtos = new List<UserDto>();
        foreach (var user in pagedUsers)
            dtos.Add(await MapToDtoAsync(user));

        return new PagedResponse<UserDto>
        {
            Items = dtos,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<UserDto?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null || (_currentTenant?.TenantId != null && user.TenantId != _currentTenant.TenantId))
        {
            return null;
        }

        return await MapToDtoAsync(user);
    }

    public async Task<(bool Success, UserDto? User, IEnumerable<string>? Errors)> CreateAsync(CreateUserDto dto, CancellationToken cancellationToken = default)
    {
        if (_currentTenant?.TenantId != null)
        {
            if (dto.TenantId.HasValue && dto.TenantId.Value != _currentTenant.TenantId.Value)
            {
                return (false, null, new[] { "Cannot create a user for a different tenant." });
            }
            if (!string.IsNullOrWhiteSpace(dto.Role) &&
                string.Equals(dto.Role.Trim(), "SystemAdmin", StringComparison.OrdinalIgnoreCase))
            {
                return (false, null, new[] { "Tenant administrators cannot assign SystemAdmin role." });
            }
        }

        var existingUser = await _userManager.FindByEmailAsync(dto.Email);
        if (existingUser != null)
        {
            return (false, null, new[] { $"A user with email '{dto.Email}' already exists." });
        }

        var user = new AppUser
        {
            UserName = !string.IsNullOrWhiteSpace(dto.UserName) ? dto.UserName : dto.Email,
            Email = dto.Email,
            FirstName = dto.FirstName,
            LastName = dto.LastName,
            PhoneNumber = dto.PhoneNumber,
            TenantId = _currentTenant?.TenantId ?? dto.TenantId
        };

        var result = await _userManager.CreateAsync(user, dto.Password);
        if (!result.Succeeded)
        {
            return (false, null, result.Errors.Select(e => e.Description));
        }

        if (!string.IsNullOrWhiteSpace(dto.Role))
        {
            if (!await _roleManager.RoleExistsAsync(dto.Role))
            {
                await _roleManager.CreateAsync(new IdentityRole(dto.Role));
            }
            await _userManager.AddToRoleAsync(user, dto.Role);
        }

        var userDto = await MapToDtoAsync(user);
        if (user.TenantId.HasValue)
        {
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                user.TenantId,
                new[] { "Admin" },
                new NotificationDto
                {
                    TenantId = user.TenantId,
                    Title = "Account Created",
                    Message = $"New {dto.Role} account created for {user.FirstName} {user.LastName} ({user.Email}).",
                    Type = "info",
                    Icon = "manage_accounts",
                    RelatedEntityType = "Account",
                    Link = "/users"
                },
                cancellationToken: cancellationToken);
        }
        return (true, userDto, null);
    }

    public async Task<(bool Success, UserDto? User, IEnumerable<string>? Errors)> UpdateAsync(string id, UpdateUserDto dto, CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null || (_currentTenant?.TenantId != null && user.TenantId != _currentTenant.TenantId))
        {
            return (false, null, new[] { "User not found." });
        }

        if (_currentTenant?.TenantId != null)
        {
            if (dto.TenantId.HasValue && dto.TenantId.Value != _currentTenant.TenantId.Value)
            {
                return (false, null, new[] { "Cannot reassign user to a different tenant." });
            }
            if (!string.IsNullOrWhiteSpace(dto.Role) &&
                string.Equals(dto.Role.Trim(), "SystemAdmin", StringComparison.OrdinalIgnoreCase))
            {
                return (false, null, new[] { "Tenant administrators cannot assign SystemAdmin role." });
            }
        }

        user.Email = dto.Email;
        user.UserName = !string.IsNullOrWhiteSpace(dto.UserName) ? dto.UserName : dto.Email;
        user.FirstName = dto.FirstName;
        user.LastName = dto.LastName;
        user.PhoneNumber = dto.PhoneNumber;
        if (_currentTenant?.TenantId != null)
        {
            user.TenantId = _currentTenant.TenantId;
        }
        else if (dto.TenantId.HasValue)
        {
            if (dto.TenantId.Value == Guid.Empty)
            {
                return (false, null, new[] { "Invalid Tenant ID. Cannot be an empty GUID." });
            }
            user.TenantId = dto.TenantId;
        }

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            return (false, null, result.Errors.Select(e => e.Description));
        }

        if (!string.IsNullOrWhiteSpace(dto.Role))
        {
            var currentRoles = await _userManager.GetRolesAsync(user);
            var changingFromAdmin = currentRoles.Any(r => string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase))
                && !string.Equals(dto.Role.Trim(), "Admin", StringComparison.OrdinalIgnoreCase);

            if (changingFromAdmin && user.TenantId.HasValue && _permissionService != null)
            {
                var hasOther = await _permissionService.HasOtherActivePermissionManagerAsync(user.TenantId, user.Id, cancellationToken);
                if (!hasOther)
                {
                    return (false, null, new[] { "Cannot change the role of the last active administrator who can manage permissions." });
                }
            }

            await _userManager.RemoveFromRolesAsync(user, currentRoles);

            if (!await _roleManager.RoleExistsAsync(dto.Role))
            {
                await _roleManager.CreateAsync(new IdentityRole(dto.Role));
            }
            await _userManager.AddToRoleAsync(user, dto.Role);
            _permissionService?.InvalidateUserCache(user.Id);
            if (_permissionChangeNotifier != null)
            {
                await _permissionChangeNotifier.NotifyUserPermissionsUpdatedAsync(user.TenantId, user.Id, cancellationToken);
            }
        }

        var userDto = await MapToDtoAsync(user);
        await NotificationDispatchHelper.TryQueueUserNotificationAsync(
            _taskQueue,
            _notificationService,
            user.TenantId,
            user.Id,
            new NotificationDto
            {
                TenantId = user.TenantId,
                Title = "Account Updated",
                Message = !string.IsNullOrWhiteSpace(dto.Role)
                    ? $"Your account details and role ({dto.Role}) were updated by an administrator."
                    : "Your account profile details were updated by an administrator.",
                Type = "info",
                Icon = "manage_accounts",
                RelatedEntityType = "Account",
                Link = "/profile"
            },
            cancellationToken: cancellationToken);
        return (true, userDto, null);
    }

    public async Task<(bool Success, UserDto? User, IEnumerable<string>? Errors)> UpdatePreferencesAsync(string id, UpdateUserPreferencesDto dto, CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null)
        {
            return (false, null, new[] { "User not found." });
        }

        user.PreferredLanguage = dto.PreferredLanguage;

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            return (false, null, result.Errors.Select(e => e.Description));
        }

        var userDto = await MapToDtoAsync(user);
        return (true, userDto, null);
    }

    public async Task<(bool Success, IEnumerable<string>? Errors)> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null || (_currentTenant?.TenantId != null && user.TenantId != _currentTenant.TenantId))
        {
            return (false, new[] { "User not found." });
        }

        if (user.TenantId.HasValue && _permissionService != null)
        {
            var userRoles = await _userManager.GetRolesAsync(user);
            if (userRoles.Any(r => string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase)))
            {
                var hasOther = await _permissionService.HasOtherActivePermissionManagerAsync(user.TenantId, user.Id, cancellationToken);
                if (!hasOther)
                {
                    return (false, new[] { "Cannot delete the last active administrator who can manage permissions." });
                }
            }
        }

        var result = await _userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            return (false, result.Errors.Select(e => e.Description));
        }

        _permissionService?.InvalidateUserCache(user.Id);
        return (true, null);
    }

    public async Task<(bool Success, bool IsLockedOut, IEnumerable<string>? Errors)> ToggleLockoutAsync(string id, CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null || (_currentTenant?.TenantId != null && user.TenantId != _currentTenant.TenantId))
        {
            return (false, false, new[] { "User not found." });
        }

        var isCurrentlyLocked = await _userManager.IsLockedOutAsync(user);
        IdentityResult result;

        if (!isCurrentlyLocked && user.TenantId.HasValue && _permissionService != null)
        {
            var userRoles = await _userManager.GetRolesAsync(user);
            if (userRoles.Any(r => string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase)))
            {
                var hasOther = await _permissionService.HasOtherActivePermissionManagerAsync(user.TenantId, user.Id, cancellationToken);
                if (!hasOther)
                {
                    return (false, isCurrentlyLocked, new[] { "Cannot deactivate the last active administrator who can manage permissions." });
                }
            }
        }

        if (isCurrentlyLocked)
        {
            result = await _userManager.SetLockoutEndDateAsync(user, null);
        }
        else
        {
            await _userManager.SetLockoutEnabledAsync(user, true);
            result = await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddYears(100));
        }

        if (!result.Succeeded)
        {
            return (false, isCurrentlyLocked, result.Errors.Select(e => e.Description));
        }

        _permissionService?.InvalidateUserCache(user.Id);
        if (_permissionChangeNotifier != null)
        {
            await _permissionChangeNotifier.NotifyUserPermissionsUpdatedAsync(user.TenantId, user.Id, cancellationToken);
        }

        var nowLocked = !isCurrentlyLocked;
        if (user.TenantId.HasValue)
        {
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                user.TenantId,
                new[] { "Admin" },
                new NotificationDto
                {
                    TenantId = user.TenantId,
                    Title = "Account Status Changed",
                    Message = $"Account for {user.FirstName} {user.LastName} ({user.Email}) was {(nowLocked ? "locked" : "unlocked")}.",
                    Type = nowLocked ? "warning" : "info",
                    Icon = "manage_accounts",
                    RelatedEntityType = "Account",
                    Link = "/users"
                },
                cancellationToken: cancellationToken);
        }

        if (!nowLocked)
        {
            await NotificationDispatchHelper.TryQueueUserNotificationAsync(
                _taskQueue,
                _notificationService,
                user.TenantId,
                user.Id,
                new NotificationDto
                {
                    TenantId = user.TenantId,
                    Title = "Account Unlocked",
                    Message = "Your user account has been unlocked by an administrator.",
                    Type = "success",
                    Icon = "manage_accounts",
                    RelatedEntityType = "Account",
                    Link = "/profile"
                },
                cancellationToken: cancellationToken);
        }

        return (true, nowLocked, null);
    }

    private async Task<UserDto> MapToDtoAsync(AppUser user)
    {
        var roles = await _userManager.GetRolesAsync(user);
        var isLockedOut = await _userManager.IsLockedOutAsync(user);

        return new UserDto
        {
            Id = user.Id,
            Email = user.Email ?? string.Empty,
            UserName = user.UserName ?? string.Empty,
            FirstName = user.FirstName,
            LastName = user.LastName,
            PhoneNumber = user.PhoneNumber,
            TenantId = user.TenantId,
            Roles = roles,
            IsLockedOut = isLockedOut,
            PreferredLanguage = user.PreferredLanguage
        };
    }
}
