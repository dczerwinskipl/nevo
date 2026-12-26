namespace NEvo.Web.Authorization;

/// <summary>
/// Claim types used to turn the authenticated <see cref="System.Security.Claims.ClaimsPrincipal"/> into an execution identity.
/// Resolution order: <c>principal_kind</c> claim → <c>client_id</c> with (no <c>sub</c> or <c>sub == client_id</c>) → <c>sub</c> → none.
/// </summary>
public sealed class HttpIdentityOptions
{
    public string SubjectClaimType { get; set; } = "sub";

    public string ClientIdClaimType { get; set; } = "client_id";

    /// <summary>Values: <c>user</c> or <c>service</c>.</summary>
    public string PrincipalKindClaimType { get; set; } = "principal_kind";
}
