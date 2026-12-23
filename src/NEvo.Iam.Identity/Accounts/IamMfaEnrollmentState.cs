using System.Globalization;
using System.Security.Cryptography;

namespace NEvo.Iam.Identity.Accounts;

/// <summary>
/// The server side of one pending enrollment, kept in Identity's user token store. It holds no secret: <see cref="Ticket"/> is the
/// hash of the enrollment cookie's ticket (empty for a signed-in account) and <see cref="Stamp"/> the security stamp it is valid
/// for, so a password change or reset, or any other change of the stamp, invalidates it.
/// </summary>
internal sealed record IamMfaEnrollmentState(string Ticket, string Stamp, DateTimeOffset ExpiresAt, bool Authorized)
{
    /// <summary>The login provider of NEvo's entries in the user token store.</summary>
    private const string Provider = "[NevoIam]";

    private const string Pending = "MfaEnrollment";

    /// <summary>Set by the first completed enrollment and never removed: it ends the bootstrap enrollment code.</summary>
    private const string Enrolled = "MfaEnrolledOnce";

    public static string NewTicket() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static async Task<IamMfaEnrollmentState?> ReadAsync(IamAccountScope scope, IamUser user)
    {
        var value = await scope.Users.GetAuthenticationTokenAsync(user, Provider, Pending);
        var parts = value?.Split('|');
        return parts is [var ticket, var stamp, var expires, var authorized]
            ? new IamMfaEnrollmentState(ticket, stamp, new DateTimeOffset(long.Parse(expires, CultureInfo.InvariantCulture), TimeSpan.Zero),
                authorized == "1")
            : null;
    }

    public async Task WriteAsync(IamAccountScope scope, IamUser user)
        => IamAccountScope.Ensure(await scope.Users.SetAuthenticationTokenAsync(user, Provider, Pending,
            string.Join('|', Ticket, Stamp, ExpiresAt.UtcTicks.ToString(CultureInfo.InvariantCulture), Authorized ? "1" : "0")));

    public static async Task CompleteAsync(IamAccountScope scope, IamUser user)
    {
        IamAccountScope.Ensure(await scope.Users.RemoveAuthenticationTokenAsync(user, Provider, Pending));
        IamAccountScope.Ensure(await scope.Users.SetAuthenticationTokenAsync(user, Provider, Enrolled, "1"));
    }

    public static async Task<bool> WasEnrolledAsync(IamAccountScope scope, IamUser user)
        => await scope.Users.GetAuthenticationTokenAsync(user, Provider, Enrolled) is not null;
}
