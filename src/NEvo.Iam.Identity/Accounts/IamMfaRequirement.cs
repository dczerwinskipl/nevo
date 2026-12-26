using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Management;

namespace NEvo.Iam.Identity.Accounts;

/// <summary>
/// The MFA rule (architecture §7a, §7c): outside Development an account whose effective access contains any IAM management
/// permission must use a second factor before it gets a session or a token. The claim and the Development exception are those of
/// <see cref="IamMfaRule"/>.
/// </summary>
internal sealed class IamMfaRequirement(IamMfaRule rule, IamDefinitions definitions, IPermissionRegistry registry)
{
    public async Task<bool> AppliesAsync(IamDbContext db, string userId, CancellationToken cancellationToken)
    {
        Check.Null(db);
        if (rule.IsExempt)
            return false;

        var access = await IamEffectiveAccess.ReadSubjectAsync(db, "user", userId, cancellationToken);
        return IamEffectiveAccess.Evaluate(access.Source, registry).Grants.Any(g => definitions.IsManagementPermission(g.Permission));
    }
}
