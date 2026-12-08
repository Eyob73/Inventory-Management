using Inventory_Management.Application.DTOs.Auth;

namespace Inventory_Management.Application.Interfaces.Services;

public interface IAuthService
{
    Task<(bool Success, IEnumerable<string>? Errors, bool AlreadyExists)> RegisterAsync(RegisterRequestDto request);
    Task<(string AccessToken, string RefreshToken, DateTime ExpiresAt, bool RememberMe)> LoginAsync(LoginRequestDto request);
    Task LogoutAsync(string? refreshToken);
    Task<(string AccessToken, string RefreshToken, DateTime ExpiresAt, bool RememberMe)> RefreshAsync(string refreshToken);
    Task ForgotPasswordAsync(ForgotPasswordRequestDto request, string clientUri);
    Task<(bool Success, IEnumerable<string>? Errors)> ResetPasswordAsync(ResetPasswordRequestDto request);
}
