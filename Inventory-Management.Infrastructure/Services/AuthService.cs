using System.Linq;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Auth;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Infrastructure.Persistence.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Infrastructure.Services;

public class AuthService : IAuthService
{
    private readonly UserManager<AppUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly AppDbContext _context;
    private readonly TokenService _tokenService;
    private readonly IEmailService _emailService;
    private readonly INotificationService? _notificationService;
    private readonly IBackgroundTaskQueue? _taskQueue;

    public AuthService(
        UserManager<AppUser> userManager,
        RoleManager<IdentityRole> roleManager,
        AppDbContext context,
        TokenService tokenService,
        IEmailService emailService,
        INotificationService? notificationService = null,
        IBackgroundTaskQueue? taskQueue = null)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _context = context;
        _tokenService = tokenService;
        _emailService = emailService;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
    }

    public async Task<(bool Success, IEnumerable<string>? Errors, bool AlreadyExists)> RegisterAsync(RegisterRequestDto request)
    {
        var existingUser = await _userManager.FindByEmailAsync(request.Email);
        if (existingUser != null)
        {
            return (false, null, true);
        }
        var user = new AppUser
        {
            UserName = request.Email,
            Email = request.Email,
            FirstName = request.FirstName,
            LastName = request.LastName,
            TenantId = request.TenantId
        };
        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            var errors = result.Errors.Select(e => e.Description);
            return (false, errors, false);
        }
        if (!await _roleManager.RoleExistsAsync(request.Role))
        {
            await _roleManager.CreateAsync(new IdentityRole(request.Role));
        }
        await _userManager.AddToRoleAsync(user, request.Role);
        return (true, null, false);
    }

    public async Task<(string AccessToken, string RefreshToken, DateTime ExpiresAt, bool RememberMe)> LoginAsync(LoginRequestDto request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null) throw new InvalidOperationException("Invalid credentials.");
        if (await _userManager.IsLockedOutAsync(user))
        {
            throw new InvalidOperationException("Account locked due to multiple failed login attempts.");
        }
        var validPassword = await _userManager.CheckPasswordAsync(user, request.Password);
        if (!validPassword)
        {
            await _userManager.AccessFailedAsync(user);
            if (user.TenantId.HasValue && await _userManager.IsLockedOutAsync(user))
            {
                await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                    _taskQueue,
                    _notificationService,
                    user.TenantId,
                    new[] { "Admin" },
                    new NotificationDto
                    {
                        TenantId = user.TenantId,
                        Title = "Account Locked",
                        Message = $"Account for {user.Email} was temporarily locked after repeated failed login attempts.",
                        Type = "danger",
                        Icon = "error",
                        RelatedEntityType = "Account",
                        Link = "/users"
                    });
            }
            throw new InvalidOperationException("Invalid credentials.");
        }

        // Check tenant status — block login if company is suspended or deactivated
        string? tenantName = null;
        if (user.TenantId.HasValue)
        {
            var tenant = await _context.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == user.TenantId.Value);

            if (tenant == null)
            {
                throw new InvalidOperationException("Your company account could not be found. Please contact support.");
            }

            if (tenant.Status == Domain.Enums.TenantStatus.Suspended)
            {
                throw new InvalidOperationException("Your company account has been suspended. Please contact the system administrator.");
            }

            if (tenant.Status == Domain.Enums.TenantStatus.Deactivated || !tenant.IsActive)
            {
                throw new InvalidOperationException("Your company account has been deactivated. Please contact the system administrator.");
            }
            
            tenantName = tenant.Name;
        }

        await _userManager.ResetAccessFailedCountAsync(user);
        var roles = await _userManager.GetRolesAsync(user);
        var accessToken = _tokenService.GenerateJwt(user, roles, tenantName);
        var now = DateTime.UtcNow;
        var sessionLifetime = request.RememberMe ? TimeSpan.FromDays(30) : TimeSpan.FromDays(7);
        var expiresAt = now.Add(sessionLifetime);
        var refreshToken = new RefreshToken
        {
            Token = Guid.NewGuid().ToString("N"),
            UserId = user.Id,
            ExpiresAt = expiresAt,
            IsUsed = false,
            IsRevoked = false,
            RememberMe = request.RememberMe,
            SessionExpiresAt = expiresAt
        };
        _context.RefreshTokens.Add(refreshToken);
        await _context.SaveChangesAsync();
        return (accessToken, refreshToken.Token, expiresAt, request.RememberMe);
    }

    public async Task LogoutAsync(string? refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var storedToken = await _context.RefreshTokens
            .FirstOrDefaultAsync(rt => rt.Token == refreshToken);

        if (storedToken == null)
        {
            return;
        }

        storedToken.IsRevoked = true;
        storedToken.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await _context.SaveChangesAsync();
    }

    public async Task<(string AccessToken, string RefreshToken, DateTime ExpiresAt, bool RememberMe)> RefreshAsync(string refreshToken)
    {
        var now = DateTime.UtcNow;
        var storedToken = await _context.RefreshTokens.FirstOrDefaultAsync(rt => rt.Token == refreshToken);
        if (storedToken == null)
        {
            throw new InvalidOperationException("Invalid refresh token.");
        }

        if (storedToken.IsRevoked)
        {
            throw new InvalidOperationException("Refresh token expired or revoked.");
        }

        // If the token was already rotated/used:
        if (storedToken.IsUsed)
        {
            // Reject if absolute session deadline already elapsed
            if (storedToken.SessionExpiresAt.HasValue && storedToken.SessionExpiresAt.Value <= now)
            {
                throw new InvalidOperationException("Refresh token expired or revoked.");
            }

            // Check if it's within the rotation grace period (storedToken.ExpiresAt stores the grace period deadline)
            if (storedToken.ExpiresAt > now)
            {
                var graceUser = await _userManager.FindByIdAsync(storedToken.UserId);
                if (graceUser == null)
                {
                    throw new InvalidOperationException("User not found.");
                }

                if (await _userManager.IsLockedOutAsync(graceUser))
                {
                    throw new InvalidOperationException("Account locked due to multiple failed login attempts.");
                }

                string? graceTenantName = null;
                if (graceUser.TenantId.HasValue)
                {
                    var tenant = await _context.Tenants
                        .AsNoTracking()
                        .FirstOrDefaultAsync(t => t.Id == graceUser.TenantId.Value);

                    if (tenant == null)
                    {
                        throw new InvalidOperationException("Your company account could not be found. Please contact support.");
                    }

                    if (tenant.Status == Domain.Enums.TenantStatus.Suspended)
                    {
                        throw new InvalidOperationException("Your company account has been suspended. Please contact the system administrator.");
                    }

                    if (tenant.Status == Domain.Enums.TenantStatus.Deactivated || !tenant.IsActive)
                    {
                        throw new InvalidOperationException("Your company account has been deactivated. Please contact the system administrator.");
                    }

                    graceTenantName = tenant.Name;
                }

                var latestToken = await _context.RefreshTokens
                    .Where(rt => rt.UserId == storedToken.UserId && !rt.IsUsed && !rt.IsRevoked && rt.ExpiresAt > now)
                    .OrderByDescending(rt => rt.Id)
                    .FirstOrDefaultAsync();

                var graceRoles = await _userManager.GetRolesAsync(graceUser);
                var graceAccessToken = _tokenService.GenerateJwt(graceUser, graceRoles, graceTenantName);
                var graceExpiresAt = latestToken?.SessionExpiresAt
                    ?? latestToken?.ExpiresAt
                    ?? storedToken.SessionExpiresAt
                    ?? now.AddDays(storedToken.RememberMe ? 30 : 7);

                return (graceAccessToken, latestToken?.Token ?? storedToken.Token, graceExpiresAt, latestToken?.RememberMe ?? storedToken.RememberMe);
            }

            // Outside the grace period: genuine reuse / token theft
            var userTokens = await _context.RefreshTokens
                .Where(rt => rt.UserId == storedToken.UserId)
                .ToListAsync();
            foreach (var t in userTokens)
            {
                t.IsRevoked = true;
            }
            await _context.SaveChangesAsync();
            throw new InvalidOperationException("Token theft detected. All user sessions revoked.");
        }

        var effectiveExpiry = storedToken.SessionExpiresAt ?? storedToken.ExpiresAt;
        if (storedToken.ExpiresAt <= now || effectiveExpiry <= now)
        {
            throw new InvalidOperationException("Refresh token expired or revoked.");
        }

        var user = await _userManager.FindByIdAsync(storedToken.UserId);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        if (await _userManager.IsLockedOutAsync(user))
        {
            throw new InvalidOperationException("Account locked due to multiple failed login attempts.");
        }

        string? tenantName = null;
        if (user.TenantId.HasValue)
        {
            var tenant = await _context.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == user.TenantId.Value);

            if (tenant == null)
            {
                throw new InvalidOperationException("Your company account could not be found. Please contact support.");
            }

            if (tenant.Status == Domain.Enums.TenantStatus.Suspended)
            {
                throw new InvalidOperationException("Your company account has been suspended. Please contact the system administrator.");
            }

            if (tenant.Status == Domain.Enums.TenantStatus.Deactivated || !tenant.IsActive)
            {
                throw new InvalidOperationException("Your company account has been deactivated. Please contact the system administrator.");
            }

            tenantName = tenant.Name;
        }

        // Preserve original session deadline across token rotations (30 days for RememberMe, 7 days standard)
        var sessionExpiresAt = storedToken.SessionExpiresAt ?? storedToken.ExpiresAt;
        storedToken.IsUsed = true;
        storedToken.SessionExpiresAt = sessionExpiresAt;
        storedToken.ExpiresAt = now.AddSeconds(60);

        var newRefreshToken = new RefreshToken
        {
            Token = Guid.NewGuid().ToString("N"),
            UserId = storedToken.UserId,
            ExpiresAt = sessionExpiresAt,
            IsUsed = false,
            IsRevoked = false,
            RememberMe = storedToken.RememberMe,
            SessionExpiresAt = sessionExpiresAt
        };
        _context.RefreshTokens.Add(newRefreshToken);
        await _context.SaveChangesAsync();

        var roles = await _userManager.GetRolesAsync(user);
        var newAccessToken = _tokenService.GenerateJwt(user, roles, tenantName);
        return (newAccessToken, newRefreshToken.Token, sessionExpiresAt, storedToken.RememberMe);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequestDto request, string clientUri)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null)
        {
            // Do not reveal whether user exists for security (prevent account enumeration)
            return;
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var encodedToken = System.Web.HttpUtility.UrlEncode(token);
        
        // Use standard URI building or string formatting
        var resetLink = $"{clientUri.TrimEnd('/')}/reset-password?token={encodedToken}&email={System.Web.HttpUtility.UrlEncode(user.Email)}";

        var subject = "Reset your password";
        var body = $@"
<p>We received a request to reset the password for your account.</p>
<p><a href='{resetLink}'>Reset Password</a></p>
<p>This link will expire in 30 minutes.</p>
<p>If you did not request a password reset, you can safely ignore this email.</p>";

        await _emailService.SendEmailAsync(user.Email!, subject, body);
    }

    public async Task<(bool Success, IEnumerable<string>? Errors)> ResetPasswordAsync(ResetPasswordRequestDto request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null)
        {
            // For security, don't indicate if the user doesn't exist
            return (false, new[] { "Invalid or expired reset link." });
        }

        var result = await _userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);

        if (!result.Succeeded)
        {
            return (false, result.Errors.Select(e => e.Description));
        }

        // Revoke all existing refresh tokens
        var userTokens = await _context.RefreshTokens
            .Where(rt => rt.UserId == user.Id && !rt.IsRevoked)
            .ToListAsync();
            
        foreach (var t in userTokens)
        {
            t.IsRevoked = true;
        }
        await _context.SaveChangesAsync();

        await NotificationDispatchHelper.TryQueueUserNotificationAsync(
            _taskQueue,
            _notificationService,
            user.TenantId,
            user.Id,
            new NotificationDto
            {
                TenantId = user.TenantId,
                Title = "Password Updated",
                Message = "Your account password was reset successfully.",
                Type = "info",
                Icon = "manage_accounts",
                RelatedEntityType = "Account",
                Link = "/profile"
            });

        return (true, null);
    }
}
