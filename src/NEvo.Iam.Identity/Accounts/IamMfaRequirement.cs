using System.Security.Claims;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Management;

namespace NEvo.Iam.Identity.Accounts;

/// <summary>
/// The MFA rule (architecture §7a, §7c): outside Development an account whose effective access contains any IAM management
/// permission must use a second factor before it gets a session or a token.
/// </summary>
internal sealed class IamMfaRequirement(IamIdentityRegistration registration, IamDefinitions definitions, IPermissionRegistry registry)
{
    /// <summary>The authentication method claim of a session or grant obtained with a second factor.</summary>
    public const string MethodClaim = "amr";

    public const string Mfa = "mfa";

    public static bool UsedMfa(ClaimsPrincipal principal) => principal.HasClaim(MethodClaim, Mfa);

    public async Task<bool> AppliesAsync(IamDbContext db, string userId, CancellationToken cancellationToken)
    {
        Check.Null(db);
        if (registration.IsDevelopment)
            return false;

        var access = await IamEffectiveAccess.ReadSubjectAsync(db, "user", userId, cancellationToken);
        return IamEffectiveAccess.Evaluate(access.Source, registry).Grants.Any(g => definitions.IsManagementPermission(g.Permission));
    }
}
