using System.Security.Claims;
using Microsoft.Extensions.Hosting;
using NEvo.Authorization;

namespace NEvo.Iam;

/// <summary>
/// The MFA rule of IAM management access (architecture §7f): the claim that proves a second factor, which execution identities
/// have proved it, and the Development exception. Without a registered <see cref="IHostEnvironment"/> the host counts as
/// production.
/// </summary>
internal sealed class IamMfaRule(IHostEnvironment? environment)
{
    /// <summary>The authentication method claim of a session, grant or token.</summary>
    public const string Claim = "amr";

    /// <summary>The name the .NET JWT handler maps <see cref="Claim"/> to by default.</summary>
    public const string MappedClaim = "http://schemas.microsoft.com/claims/authnmethodsreferences";

    /// <summary>The claim value of a second factor.</summary>
    public const string Mfa = "mfa";

    /// <summary>Development: nobody needs a second factor.</summary>
    public bool IsExempt => environment?.IsDevelopment() == true;

    /// <summary>
    /// Whether there is at least one authenticated identity and every authenticated one carries the claim. A principal merged
    /// from several authentication schemes must not borrow one user's proof for another.
    /// </summary>
    public static bool Proved(ClaimsPrincipal? principal)
    {
        var authenticated = principal?.Identities.Where(i => i.IsAuthenticated).ToList();
        return authenticated is { Count: > 0 }
               && authenticated.TrueForAll(i => i.HasClaim(Claim, Mfa) || i.HasClaim(MappedClaim, Mfa));
    }

    /// <summary>Whether IAM management permissions may reach this execution identity (the identity table of §7f).</summary>
    public bool AllowsManagement(ExecutionIdentity identity)
    {
        if (IsExempt)
            return true;

        // The claims describe the actor, so they prove nothing about a user the actor acts for.
        var delegated = identity.Subject.Match(subject => subject != identity.Actor, () => false);
        if (delegated && identity.Effective.Kind == PrincipalKind.User)
            return false;

        return identity.Actor.Kind != PrincipalKind.User || Proved(identity.ActorClaims);
    }
}
