using System.Security.Claims;
using NEvo.Authorization;

namespace NEvo.Iam.Tests;

/// <summary>Execution identities that proved a second factor, so they may use IAM management permissions.</summary>
internal static class MfaIdentity
{
    /// <summary>The principal of a canonical key, signed in with <c>amr=mfa</c>.</summary>
    public static ExecutionIdentity For(string subject) => ExecutionIdentity.For(Principal.ParseKey(subject), Claims());

    public static ClaimsPrincipal Claims() => new(new ClaimsIdentity([new Claim("amr", "mfa")], "test"));
}
