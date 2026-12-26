using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LanguageExt;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using OpenIddict.EntityFrameworkCore.Models;

namespace NEvo.Iam.Identity.Accounts;

/// <summary>What authorized an enrollment: <c>issued</c> (with its issuer, none for trusted host code) or <c>bootstrap</c>.</summary>
internal sealed record EnrollmentAuthorization(string Kind, Principal? Issuer)
{
    public const string Issued = "issued";
    public const string Bootstrap = "bootstrap";

    public IReadOnlyDictionary<string, string> Details
        => Issuer is null
            ? AuditDetails.Of(("authorization", Kind))
            : AuditDetails.Of(("authorization", Kind), ("issuer", Issuer.ToKey()));
}

/// <summary>
/// Enrollment codes (architecture §7f, DEC-33): one per account in Identity's user token store, of which only the SHA-256 hash is
/// kept, with the expiry, the security stamp and the issuer.
/// </summary>
internal sealed class IamEnrollmentCodes(
    IOptions<IamIdentityOptions> options, IOptions<IamOptions> iamOptions, IPermissionRegistry registry, TimeProvider clock)
{
    private const string Provider = "[NevoIam]";

    private const string Name = "MfaEnrollmentCode";

    /// <summary>The Base64Url length of 32 bytes.</summary>
    private const int Length = 43;

    public static string NewCode()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool HasCodeForm(string? code)
        => code is { Length: Length } && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Stores the code, which replaces the account's previous one. Returns when it expires.</summary>
    public async Task<DateTimeOffset> StoreAsync(UserManager<IamUser> users, IamUser user, string code, Principal? issuer)
    {
        var expires = clock.GetUtcNow() + options.Value.MfaEnrollmentCodeLifetime;
        // The issuer comes last: a principal id may contain the separator.
        var value = string.Join('|', IamAccountOperations.Hash(code),
            expires.UtcTicks.ToString(CultureInfo.InvariantCulture),
            await users.GetSecurityStampAsync(user), issuer?.ToKey() ?? "");
        IamAccountScope.Ensure(await users.SetAuthenticationTokenAsync(user, Provider, Name, value));
        return expires;
    }

    /// <summary>
    /// Accepts the account's issued code, which is consumed, or the bootstrap code of the first enrollment. Otherwise the reason
    /// of the refusal, for the audit record only.
    /// </summary>
    public async Task<(EnrollmentAuthorization? Granted, string? Reason)> RedeemAsync(
        IamAccountScope scope, IamUser user, string? code, bool afterPassword, CancellationToken cancellationToken)
    {
        const string notAuthorized = "enrollment-not-authorized";
        if (string.IsNullOrWhiteSpace(code))
            return (null, notAuthorized);
        code = code.Trim();

        if (afterPassword && await MatchingAsync(scope, user, code) is { } stored)
        {
            if (stored.Issuer is not null && !await CoversAsync(scope.Db, stored.Issuer, user.Id, cancellationToken))
                return (null, "issuer-not-authorized");

            IamAccountScope.Ensure(await scope.Users.RemoveAuthenticationTokenAsync(user, Provider, Name));
            return (new EnrollmentAuthorization(EnrollmentAuthorization.Issued, stored.Issuer), null);
        }

        var bootstrap = options.Value.BootstrapMfaEnrollmentCode;
        if (bootstrap is { Length: > 0 }
            && iamOptions.Value.BootstrapAdministratorSubject == "user:" + user.Id
            && CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(code)), SHA256.HashData(Encoding.UTF8.GetBytes(bootstrap)))
            && !await IamMfaEnrollmentState.WasEnrolledAsync(scope, user))
        {
            return (new EnrollmentAuthorization(EnrollmentAuthorization.Bootstrap, null), null);
        }

        return (null, notAuthorized);
    }

    private sealed record Stored(Principal? Issuer);

    private async Task<Stored?> MatchingAsync(IamAccountScope scope, IamUser user, string code)
    {
        var value = await scope.Users.GetAuthenticationTokenAsync(user, Provider, Name);
        if (value?.Split('|', 4) is not [var hash, var expires, var stamp, var issuer])
            return null;

        var matches = CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(IamAccountOperations.Hash(code)), Encoding.ASCII.GetBytes(hash));
        return matches
               && long.Parse(expires, CultureInfo.InvariantCulture) > clock.GetUtcNow().UtcTicks
               && stamp == await scope.Users.GetSecurityStampAsync(user)
            ? new Stored(issuer.Length == 0 ? null : Principal.ParseKey(issuer))
            : null;
    }

    /// <summary>
    /// The check of the issuance, repeated on the stored access (§7f): the issuer is still usable, still manages accounts and
    /// covers every grant of the account. A permission this host does not register fails closed.
    /// </summary>
    private async Task<bool> CoversAsync(IamDbContext db, Principal issuer, string userId, CancellationToken cancellationToken)
    {
        var usable = issuer.Kind switch
        {
            PrincipalKind.User => await db.Set<IamUser>().AsNoTracking()
                .AnyAsync(u => u.Id == issuer.Id && !u.IsDeactivated, cancellationToken),
            PrincipalKind.Service => await db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking()
                .AnyAsync(c => c.ClientId == issuer.Id, cancellationToken),
            _ => false
        };
        if (!usable)
            return false;

        var held = IamEffectiveAccess.Evaluate(
            (await IamEffectiveAccess.ReadSubjectAsync(db, SubjectKinds.Of(issuer.Kind), issuer.Id, cancellationToken)).Source,
            registry).Grants;
        if (!held.Any(g => g.Permission == ManageAccounts.Descriptor.Id))
            return false;

        var account = IamEffectiveAccess.Evaluate(
            (await IamEffectiveAccess.ReadSubjectAsync(db, "user", userId, cancellationToken)).Source, registry);
        return account.Diagnostics.All(d => d.Kind != GrantDiagnosticKind.UnknownPermission)
               && account.Grants.All(wanted => held.Any(own => AntiEscalationGuard.Covers(own, wanted)));
    }
}

internal sealed class IamMfaEnrollmentAuthorization(IamAccountOperations operations, IamEnrollmentCodes codes)
    : IIamMfaEnrollmentAuthorization
{
    public Task<Either<Exception, string>> CreateCodeAsync(string userId, CancellationToken cancellationToken)
        => operations.RunAsync("iam.account.authorize-mfa-enrollment", async (scope, token) =>
        {
            var user = await scope.FindAsync(userId, token) ?? throw new IamAccountOperationException("UserNotFound");
            var code = IamEnrollmentCodes.NewCode();
            var expires = await codes.StoreAsync(scope.Users, user, code, issuer: null);
            scope.Log.Record(new AuditEvent("mfa.enrollment-authorized", "user:" + user.Id,
                AuditDetails.Of(("expires", expires.ToString("O", CultureInfo.InvariantCulture)))));
            return code;
        }, cancellationToken);
}
