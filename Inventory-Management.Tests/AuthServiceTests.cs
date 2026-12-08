using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Inventory_Management.Application.DTOs.Auth;
using Inventory_Management.Application.DTOs.User;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Inventory_Management.Tests;

public class AuthServiceTests : IDisposable
{
    private readonly AppDbContext _context;
    private readonly Mock<UserManager<AppUser>> _userManagerMock;
    private readonly Mock<RoleManager<IdentityRole>> _roleManagerMock;
    private readonly Mock<IEmailService> _emailServiceMock;
    private readonly TokenService _tokenService;
    private readonly AuthService _authService;

    private readonly AppUser _testUser;
    private readonly Tenant _testTenant;

    public AuthServiceTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _context = new AppDbContext(options);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "Jwt:Key", "SuperSecretKeyForTestingAuthTokenPersistence12345!" },
                { "Jwt:Issuer", "InventoryApi" },
                { "Jwt:Audience", "InventoryClients" },
                { "Jwt:ExpiryMinutes", "15" }
            })
            .Build();
        _tokenService = new TokenService(config);

        var userStoreMock = new Mock<IUserStore<AppUser>>();
        _userManagerMock = new Mock<UserManager<AppUser>>(
            userStoreMock.Object, null!, null!, null!, null!, null!, null!, null!, null!);

        var roleStoreMock = new Mock<IRoleStore<IdentityRole>>();
        _roleManagerMock = new Mock<RoleManager<IdentityRole>>(
            roleStoreMock.Object, null!, null!, null!, null!);

        _emailServiceMock = new Mock<IEmailService>();

        _authService = new AuthService(
            _userManagerMock.Object,
            _roleManagerMock.Object,
            _context,
            _tokenService,
            _emailServiceMock.Object);

        _testTenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Test Company",
            IsActive = true,
            Status = TenantStatus.Active
        };
        _context.Tenants.Add(_testTenant);

        _testUser = new AppUser
        {
            Id = "user-123",
            UserName = "test@example.com",
            Email = "test@example.com",
            FirstName = "Test",
            LastName = "User",
            TenantId = _testTenant.Id
        };

        _userManagerMock.Setup(m => m.FindByIdAsync(_testUser.Id))
            .ReturnsAsync(_testUser);
        _userManagerMock.Setup(m => m.IsLockedOutAsync(It.IsAny<AppUser>()))
            .ReturnsAsync(false);
        _userManagerMock.Setup(m => m.GetRolesAsync(It.IsAny<AppUser>()))
            .ReturnsAsync(new List<string> { "Staff" });

        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public async Task RefreshAsync_ValidActiveToken_RotatesTokenAndSetsGracePeriod()
    {
        var activeToken = new RefreshToken
        {
            Token = "active-token-1",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            IsUsed = false,
            IsRevoked = false
        };
        _context.RefreshTokens.Add(activeToken);
        await _context.SaveChangesAsync();

        var result = await _authService.RefreshAsync("active-token-1");

        Assert.NotNull(result.AccessToken);
        Assert.NotNull(result.RefreshToken);
        Assert.NotEqual("active-token-1", result.RefreshToken);

        var previousToken = await _context.RefreshTokens.FirstAsync(rt => rt.Token == "active-token-1");
        Assert.True(previousToken.IsUsed);
        // ExpiresAt was set to 60s in the future as the grace period
        Assert.True(previousToken.ExpiresAt > DateTime.UtcNow);
        Assert.True(previousToken.ExpiresAt <= DateTime.UtcNow.AddSeconds(65));

        var newToken = await _context.RefreshTokens.FirstAsync(rt => rt.Token == result.RefreshToken);
        Assert.False(newToken.IsUsed);
        Assert.False(newToken.IsRevoked);
    }

    [Fact]
    public async Task RefreshAsync_ConcurrentRequestWithinGracePeriod_ReturnsLatestActiveTokenWithoutTheftDetection()
    {
        // First token rotated
        var rotatedToken = new RefreshToken
        {
            Token = "rotated-token-1",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddSeconds(55), // within 60s grace period
            IsUsed = true,
            IsRevoked = false
        };
        var latestActiveToken = new RefreshToken
        {
            Token = "latest-active-token",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            IsUsed = false,
            IsRevoked = false
        };
        _context.RefreshTokens.AddRange(rotatedToken, latestActiveToken);
        await _context.SaveChangesAsync();

        // A concurrent API call sending the already-rotated token within grace period
        var result = await _authService.RefreshAsync("rotated-token-1");

        Assert.NotNull(result.AccessToken);
        Assert.Equal("latest-active-token", result.RefreshToken);

        // Ensure session was NOT revoked
        var activeInDb = await _context.RefreshTokens.FirstAsync(rt => rt.Token == "latest-active-token");
        Assert.False(activeInDb.IsRevoked);
    }

    [Fact]
    public async Task RefreshAsync_ReusedTokenAfterGracePeriod_DetectsTheftAndRevokesAllSessions()
    {
        var expiredUsedToken = new RefreshToken
        {
            Token = "stolen-token",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddSeconds(-10), // Grace period passed
            IsUsed = true,
            IsRevoked = false
        };
        var otherActiveToken = new RefreshToken
        {
            Token = "legitimate-token",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            IsUsed = false,
            IsRevoked = false
        };
        _context.RefreshTokens.AddRange(expiredUsedToken, otherActiveToken);
        await _context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _authService.RefreshAsync("stolen-token"));

        Assert.Contains("Token theft detected", ex.Message);

        var legitInDb = await _context.RefreshTokens.FirstAsync(rt => rt.Token == "legitimate-token");
        Assert.True(legitInDb.IsRevoked);
    }

    [Fact]
    public async Task RefreshAsync_RevokedToken_ThrowsException()
    {
        var revokedToken = new RefreshToken
        {
            Token = "revoked-token",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            IsUsed = false,
            IsRevoked = true
        };
        _context.RefreshTokens.Add(revokedToken);
        await _context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _authService.RefreshAsync("revoked-token"));

        Assert.Equal("Refresh token expired or revoked.", ex.Message);
    }

    [Fact]
    public async Task RefreshAsync_SuspendedTenant_ThrowsException()
    {
        _testTenant.Status = TenantStatus.Suspended;
        _context.Tenants.Update(_testTenant);

        var token = new RefreshToken
        {
            Token = "tenant-suspended-token",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            IsUsed = false,
            IsRevoked = false
        };
        _context.RefreshTokens.Add(token);
        await _context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _authService.RefreshAsync("tenant-suspended-token"));

        Assert.Contains("suspended", ex.Message);
    }

    [Fact]
    public async Task LogoutAsync_ValidToken_RevokesTokenImmediately()
    {
        var token = new RefreshToken
        {
            Token = "token-to-logout",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            IsUsed = false,
            IsRevoked = false
        };
        _context.RefreshTokens.Add(token);
        await _context.SaveChangesAsync();

        await _authService.LogoutAsync("token-to-logout");

        var tokenInDb = await _context.RefreshTokens.FirstAsync(rt => rt.Token == "token-to-logout");
        Assert.True(tokenInDb.IsRevoked);
        Assert.True(tokenInDb.ExpiresAt < DateTime.UtcNow);
    }

    [Fact]
    public async Task LoginAsync_WithRememberMeTrue_Issues30DaySessionAndPreservesFlag()
    {
        _userManagerMock.Setup(m => m.FindByEmailAsync(_testUser.Email!))
            .ReturnsAsync(_testUser);
        _userManagerMock.Setup(m => m.CheckPasswordAsync(_testUser, "123456"))
            .ReturnsAsync(true);
        _userManagerMock.Setup(m => m.ResetAccessFailedCountAsync(_testUser))
            .ReturnsAsync(IdentityResult.Success);

        var before = DateTime.UtcNow;
        var result = await _authService.LoginAsync(new LoginRequestDto(_testUser.Email!, "123456", RememberMe: true));
        var after = DateTime.UtcNow;

        Assert.True(result.RememberMe);
        Assert.InRange(result.ExpiresAt, before.AddDays(30).AddSeconds(-2), after.AddDays(30).AddSeconds(2));

        var stored = await _context.RefreshTokens.FirstAsync(rt => rt.Token == result.RefreshToken);
        Assert.True(stored.RememberMe);
        Assert.Equal(result.ExpiresAt, stored.SessionExpiresAt);
        Assert.Equal(result.ExpiresAt, stored.ExpiresAt);
    }

    [Fact]
    public async Task LoginAsync_WithRememberMeFalse_Issues7DayStandardSession()
    {
        _userManagerMock.Setup(m => m.FindByEmailAsync(_testUser.Email!))
            .ReturnsAsync(_testUser);
        _userManagerMock.Setup(m => m.CheckPasswordAsync(_testUser, "abc123"))
            .ReturnsAsync(true);
        _userManagerMock.Setup(m => m.ResetAccessFailedCountAsync(_testUser))
            .ReturnsAsync(IdentityResult.Success);

        var before = DateTime.UtcNow;
        var result = await _authService.LoginAsync(new LoginRequestDto(_testUser.Email!, "abc123", RememberMe: false));
        var after = DateTime.UtcNow;

        Assert.False(result.RememberMe);
        Assert.InRange(result.ExpiresAt, before.AddDays(7).AddSeconds(-2), after.AddDays(7).AddSeconds(2));

        var stored = await _context.RefreshTokens.FirstAsync(rt => rt.Token == result.RefreshToken);
        Assert.False(stored.RememberMe);
        Assert.Equal(result.ExpiresAt, stored.SessionExpiresAt);
    }

    [Fact]
    public async Task RefreshAsync_RememberMeSession_Preserves30DayDeadlineAcrossRotations()
    {
        var originalDeadline = DateTime.UtcNow.AddDays(24);
        var token = new RefreshToken
        {
            Token = "remember-me-token-1",
            UserId = _testUser.Id,
            ExpiresAt = originalDeadline,
            SessionExpiresAt = originalDeadline,
            RememberMe = true,
            IsUsed = false,
            IsRevoked = false
        };
        _context.RefreshTokens.Add(token);
        await _context.SaveChangesAsync();

        var rotated = await _authService.RefreshAsync("remember-me-token-1");

        Assert.True(rotated.RememberMe);
        Assert.Equal(originalDeadline, rotated.ExpiresAt);

        var nextInDb = await _context.RefreshTokens.FirstAsync(rt => rt.Token == rotated.RefreshToken);
        Assert.True(nextInDb.RememberMe);
        Assert.Equal(originalDeadline, nextInDb.SessionExpiresAt);
        Assert.Equal(originalDeadline, nextInDb.ExpiresAt);
    }

    [Fact]
    public async Task RefreshAsync_Expired30DaySession_ThrowsException()
    {
        var expiredToken = new RefreshToken
        {
            Token = "expired-remember-me-token",
            UserId = _testUser.Id,
            ExpiresAt = DateTime.UtcNow.AddDays(1),
            SessionExpiresAt = DateTime.UtcNow.AddSeconds(-5),
            RememberMe = true,
            IsUsed = false,
            IsRevoked = false
        };
        _context.RefreshTokens.Add(expiredToken);
        await _context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _authService.RefreshAsync("expired-remember-me-token"));

        Assert.Equal("Refresh token expired or revoked.", ex.Message);
    }

    [Theory]
    [InlineData("123456", true)]
    [InlineData("abcdef", true)]
    [InlineData("abc123", true)]
    [InlineData("ABCDEF", true)]
    [InlineData("12345", false)]
    [InlineData("abc12", false)]
    public async Task PasswordPolicyAndDtos_Accept6CharSimplePasswordsAndRejectShorter(string password, bool shouldPass)
    {
        var identityOptions = new IdentityOptions();
        identityOptions.Password.RequiredLength = 6;
        identityOptions.Password.RequireLowercase = false;
        identityOptions.Password.RequireUppercase = false;
        identityOptions.Password.RequireDigit = false;
        identityOptions.Password.RequireNonAlphanumeric = false;
        identityOptions.Password.RequiredUniqueChars = 1;

        var configuredUserManager = new UserManager<AppUser>(
            new Mock<IUserStore<AppUser>>().Object,
            Options.Create(identityOptions),
            new PasswordHasher<AppUser>(),
            Array.Empty<IUserValidator<AppUser>>(),
            new[] { new PasswordValidator<AppUser>() },
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!,
            null!);

        var validator = new PasswordValidator<AppUser>();
        var identityResult = await validator.ValidateAsync(configuredUserManager, _testUser, password);
        Assert.Equal(shouldPass, identityResult.Succeeded);

        var registerDto = new RegisterRequestDto("user@acme.com", password, "Test", "User", "Staff");
        var changeDto = new ChangePasswordDto { CurrentPassword = "oldpassword", NewPassword = password };
        var resetDto = new ResetPasswordRequestDto { Token = "tok", Email = "user@acme.com", NewPassword = password };
        var createUserDto = new CreateUserDto { Email = "user@acme.com", Password = password };

        Assert.Equal(shouldPass, Validator.TryValidateObject(registerDto, new ValidationContext(registerDto), null, validateAllProperties: true));
        Assert.Equal(shouldPass, Validator.TryValidateObject(changeDto, new ValidationContext(changeDto), null, validateAllProperties: true));
        Assert.Equal(shouldPass, Validator.TryValidateObject(resetDto, new ValidationContext(resetDto), null, validateAllProperties: true));
        Assert.Equal(shouldPass, Validator.TryValidateObject(createUserDto, new ValidationContext(createUserDto), null, validateAllProperties: true));
    }
}
