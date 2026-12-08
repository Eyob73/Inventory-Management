namespace Inventory_Management.Application.DTOs.Auth;
public record LoginRequestDto(string Email, string Password, bool RememberMe = false);
