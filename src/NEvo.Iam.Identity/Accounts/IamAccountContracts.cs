using LanguageExt;
using NEvo.Audit;

namespace NEvo.Iam.Identity;

/// <summary>The outcome of a sign-in step. Only <see cref="Succeeded"/> leaves the account signed in.</summary>
public enum IamSignInResult
{
    /// <summary>The application cookie was issued.</summary>
    Succeeded,

    /// <summary>The password was right. Only the two-factor challenge was issued; post the code to <c>TwoFactorSignInAsync</c>.</summary>
    RequiresTwoFactor,

    LockedOut,

    NotAllowed,

    Failed,

    /// <summary>
    /// The password was right, but the account holds IAM management permissions and has no second factor. Only the enrollment
    /// cookie was issued, which the two enrollment calls of <see cref="IIamAccountSelfService"/> accept and nothing else does.
    /// </summary>
    MfaEnrollmentRequired
}

/// <summary>What an authenticator application needs to add the account. Show it to its owner only; never log it.</summary>
public sealed record MfaEnrollment(string SharedKey, string AuthenticatorUri);

/// <summary>
/// Interactive sign-in of local accounts. Each call is one audited operation in its own transaction, and a cookie is written only
/// after that transaction committed. A <c>Left</c> writes no cookie. Needs an HTTP request.
/// </summary>
public interface IIamSignInService
{
    Task<Either<Exception, IamSignInResult>> PasswordSignInAsync(
        string userName, string password, bool persistent, CancellationToken cancellationToken);

    /// <summary>The second step: a TOTP code or a recovery code, for the account named by the two-factor challenge.</summary>
    Task<Either<Exception, IamSignInResult>> TwoFactorSignInAsync(string code, bool persistent, CancellationToken cancellationToken);

    Task<Either<Exception, Unit>> SignOutAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Self-service of the account of the current request. Each call is one audited operation in its own transaction.
/// </summary>
public interface IIamAccountSelfService
{
    Task<Either<Exception, Unit>> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a reset token through the host's <c>IEmailSender&lt;IamUser&gt;</c>. The result is the same for an unknown account.
    /// </summary>
    Task<Either<Exception, Unit>> RequestPasswordResetAsync(string userNameOrEmail, CancellationToken cancellationToken);

    Task<Either<Exception, Unit>> ResetPasswordAsync(string userId, string token, string newPassword, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a new authenticator key for a signed-in account, or for one with the enrollment cookie, that has no second factor.
    /// An account with IAM management permissions also needs an <paramref name="authorizationCode"/>
    /// (<see cref="IIamMfaEnrollmentAuthorization"/>) outside Development.
    /// </summary>
    Task<Either<Exception, MfaEnrollment>> BeginMfaEnrollmentAsync(string? authorizationCode, CancellationToken cancellationToken);

    /// <summary>Enables the second factor once a code of the new authenticator verifies. Returns the recovery codes, once.</summary>
    Task<Either<Exception, IReadOnlyList<string>>> CompleteMfaEnrollmentAsync(string code, CancellationToken cancellationToken);

    /// <summary>Removes the second factor of the signed-in account, given a current TOTP or recovery code.</summary>
    Task<Either<Exception, Unit>> RemoveMfaAsync(string code, CancellationToken cancellationToken);
}

/// <summary>
/// Authorizes the MFA enrollment of an account that holds IAM management permissions, so that a password alone never does.
/// It performs <b>no authorization check</b>: call it only from trusted host code (an operator tool, or a management operation
/// that checked its caller), and hand the code to the account owner over a channel separate from the password.
/// </summary>
public interface IIamMfaEnrollmentAuthorization
{
    /// <summary>
    /// A time-limited code for one enrollment. It stops working when the enrollment starts, and on any change of the account's
    /// security stamp (password change or reset, MFA change).
    /// </summary>
    Task<Either<Exception, string>> CreateCodeAsync(string userId, CancellationToken cancellationToken);
}

/// <summary>A refused account operation. <see cref="Errors"/> are stable codes, for example <c>PasswordMismatch</c>.</summary>
public sealed class IamAccountOperationException(params string[] errors)
    : InvalidOperationException("The account operation was refused: " + string.Join(", ", errors) + "."), IAuditReasonCode
{
    public IReadOnlyList<string> Errors { get; } = errors;

    public string AuditReasonCode => "validation";
}

/// <summary>Too many account requests from one remote address; nothing was evaluated.</summary>
public sealed class IamRateLimitExceededException() : InvalidOperationException("Too many requests; try again later.");
