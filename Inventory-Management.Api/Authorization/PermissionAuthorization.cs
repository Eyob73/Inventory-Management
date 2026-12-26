using System.Security.Claims;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Inventory_Management.Api.Authorization;

public sealed class PermissionRequirement : IAuthorizationRequirement
{
    public IReadOnlyList<string> PermissionCodes { get; }

    public PermissionRequirement(params string[] permissionCodes)
    {
        PermissionCodes = permissionCodes;
    }
}

public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    private readonly IPermissionService _permissionService;

    public PermissionAuthorizationHandler(IPermissionService permissionService)
    {
        _permissionService = permissionService;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
            return;

        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim();
        if (string.IsNullOrWhiteSpace(userId))
            return;

        if (requirement.PermissionCodes.Count == 1)
        {
            if (await _permissionService.HasPermissionAsync(userId, requirement.PermissionCodes[0]))
                context.Succeed(requirement);
        }
        else if (await _permissionService.HasAnyPermissionAsync(userId, requirement.PermissionCodes))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>
/// Dynamically creates ASP.NET Core authorization policies for "Permission:{code}"
/// and "Permission:{code1}|{code2}" (any-of) without hardcoding every permission separately.
/// </summary>
public sealed class PermissionPolicyProvider : IAuthorizationPolicyProvider
{
    private readonly DefaultAuthorizationPolicyProvider _fallback;

    public PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
    {
        _fallback = new DefaultAuthorizationPolicyProvider(options);
    }

    public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();

    public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();

    public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(PermissionCatalog.PolicyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var raw = policyName[PermissionCatalog.PolicyPrefix.Length..];
            var codes = raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (codes.Length > 0)
            {
                var policy = new AuthorizationPolicyBuilder()
                    .RequireAuthenticatedUser()
                    .AddRequirements(new PermissionRequirement(codes))
                    .Build();
                return Task.FromResult<AuthorizationPolicy?>(policy);
            }
        }

        return _fallback.GetPolicyAsync(policyName);
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute
{
    public RequirePermissionAttribute(params string[] permissionCodes)
    {
        Policy = $"{PermissionCatalog.PolicyPrefix}{string.Join('|', permissionCodes)}";
    }
}

