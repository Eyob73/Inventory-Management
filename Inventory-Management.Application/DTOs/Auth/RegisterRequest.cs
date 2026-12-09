using System.ComponentModel.DataAnnotations;

namespace Inventory_Management.Application.DTOs.Auth;

public record RegisterRequestDto(
        [property: Required, EmailAddress] string Email,
        [property: Required, MinLength(6)] string Password,
        [property: Required] string FirstName,
        string LastName,
        string Role,
        Guid? TenantId = null
    );