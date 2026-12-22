using LanguageExt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Core;

namespace NEvo.Web.Authorization;

internal static class PermissionPolicyNames
{
    public const string Prefix = "nevo:perm:";

    public static string For(PermissionId id) => Prefix + id.Value;
}

internal sealed record PermissionRequirement(PermissionId Permission) : IAuthorizationRequirement;

/// <summary>Serves <c>nevo:perm:&lt;id&gt;</c> policies and defers every other name to the default provider.</summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : IAuthorizationPolicyProvider
{
    private readonly DefaultAuthorizationPolicyProvider _fallback = new(Check.Null(options));

    public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();

    public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();

    public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName is not null && policyName.StartsWith(PermissionPolicyNames.Prefix, StringComparison.Ordinal))
        {
            try
            {
                var id = PermissionId.Parse(policyName[PermissionPolicyNames.Prefix.Length..]);
                return Task.FromResult<AuthorizationPolicy?>(
                    new AuthorizationPolicyBuilder().AddRequirements(new PermissionRequirement(id)).Build());
            }
            catch (ArgumentException)
            {
                return Task.FromResult<AuthorizationPolicy?>(null);
            }
        }

        return _fallback.GetPolicyAsync(policyName!);
    }
}

/// <summary>
/// Presence check through <see cref="IAuthorizer"/>. Denied or unavailable identity → the requirement fails (403).
/// Any other failure (for example the access provider being down) is thrown, never turned into an allow.
/// </summary>
internal sealed class PermissionRequirementHandler(IAuthorizer authorizer, IPermissionRegistry registry)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var descriptor = registry.Find(requirement.Permission).IfNoneUnsafe((PermissionDescriptor?)null)
            ?? throw new AuthorizationConfigurationException($"Permission '{requirement.Permission}' is not registered.");

        var cancellationToken = (context.Resource as Microsoft.AspNetCore.Http.HttpContext)?.RequestAborted ?? CancellationToken.None;
        var result = await authorizer.For(descriptor).EnsureGrantedAsync(cancellationToken).ConfigureAwait(false);

        result.Match(
            Right: _ => context.Succeed(requirement),
            Left: failure =>
            {
                if (failure is not UnauthorizedAccessException)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                context.Fail(new AuthorizationFailureReason(this, failure.Message));
            });
    }
}
