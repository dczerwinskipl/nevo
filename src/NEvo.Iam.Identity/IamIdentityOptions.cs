namespace NEvo.Iam.Identity;

/// <summary>Options of <c>NEvo.Iam.Identity</c> (configuration section <c>Iam:Identity</c>).</summary>
public sealed class IamIdentityOptions
{
    public const string SectionName = "Iam:Identity";

    /// <summary>Lifetime of the two-factor challenge cookie (<c>TwoFactorUserIdScheme</c>).</summary>
    public TimeSpan TwoFactorChallengeLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Lifetime of an enrollment cookie and of the pending enrollment.</summary>
    public TimeSpan MfaEnrollmentLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Lifetime of an enrollment authorization code.</summary>
    public TimeSpan MfaEnrollmentCodeLifetime { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// A secret of at least 32 characters that authorizes the <b>first</b> MFA enrollment of the account named by
    /// <c>Iam:Bootstrap:AdministratorSubject</c>. Take it from a secret store and remove it once the administrator enrolled.
    /// </summary>
    public string? BootstrapMfaEnrollmentCode { get; set; }

    public TimeSpan PasswordResetTokenLifetime { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Sign-in, password and MFA requests one remote address may send per window.</summary>
    public int AccountRequestLimit { get; set; } = 20;

    public TimeSpan AccountRequestWindow { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The complete redirect and post-logout redirect URIs that clients may use, compared exactly as written. Only the host's
    /// configuration sets them. Empty outside Development: no URI is trusted; empty in Development: every URI is.
    /// </summary>
    public IList<string> TrustedRedirectUris { get; } = [];

    /// <summary>The name, logo, color or template of the login pages.</summary>
    public IamLoginOptions Login { get; } = new();

    /// <summary>The token issuer. Null: OpenIddict uses the address of the request.</summary>
    public Uri? Issuer { get; set; }

    /// <summary>The <c>aud</c> of an access token whose granted scopes declare no resource.</summary>
    public string Audience { get; set; } = "nevo";

    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(30);

    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Requests one remote address may send to the token, introspection and revocation endpoints per window.</summary>
    public int TokenRequestLimit { get; set; } = 60;

    public TimeSpan TokenRequestWindow { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How often expired and unusable tokens and authorizations are removed.</summary>
    public TimeSpan PruningInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Tokens and authorizations younger than this are never pruned.</summary>
    public TimeSpan PruningMinimumAge { get; set; } = TimeSpan.FromDays(14);
}
