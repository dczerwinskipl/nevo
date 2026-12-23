using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LanguageExt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NEvo.Iam.Identity.Accounts;

internal sealed class IamAccountSelfService(
    IamAccountOperations operations,
    IamMfaRequirement mfa,
    IOptions<IamIdentityOptions> options,
    IOptions<IamOptions> iamOptions,
    ILogger<IamAccountSelfService> logger) : IIamAccountSelfService
{
    private const int RecoveryCodes = 10;

    /// <summary>The account an enrollment call is for: a session, or the ticket of the enrollment cookie.</summary>
    private sealed record Enrolling(string UserId, string Ticket, IamAccountOperations.Session? Session);

    /// <summary>A committed outcome; <see cref="Errors"/> becomes the caller's <c>Left</c> after the commit.</summary>
    private sealed record Outcome<T>(T? Value, IamUser? User = null, string[]? Errors = null, Refresh? Session = null);

    /// <summary>
    /// What becomes of the application cookie once the operation committed: a new one, or none when the account needs a second
    /// factor that the session did not use.
    /// </summary>
    private sealed record Refresh(bool Persistent, bool Mfa, bool Allowed);

    public async Task<Either<Exception, Unit>> ChangePasswordAsync(
        string currentPassword, string newPassword, CancellationToken cancellationToken)
    {
        if (!operations.TryAcquire())
            return new IamRateLimitExceededException();
        if (await operations.SessionAsync() is not { } session)
            return NotSignedIn();

        var result = await operations.RunAsync("iam.account.change-password", async (scope, token) =>
        {
            var user = await scope.FindAsync(session.UserId, token);
            if (await RefuseAsync(scope, user, "password.change-failed") is { } refusal)
                return new Outcome<Unit>(default, Errors: [refusal]);

            if (!await scope.Users.CheckPasswordAsync(user!, currentPassword ?? ""))
            {
                await scope.CountFailureAsync(user!);
                scope.Deny("password.change-failed", user, "invalid-password");
                return new Outcome<Unit>(default, Errors: ["PasswordMismatch"]);
            }

            var changed = await scope.Users.ChangePasswordAsync(user!, currentPassword ?? "", newPassword ?? "");
            if (!changed.Succeeded)
                return await PolicyFailureAsync(scope, user!, "password.change-failed", changed, token);

            IamAccountScope.Ensure(await scope.Users.ResetAccessFailedCountAsync(user!));
            scope.Record("password.changed", user);
            return new Outcome<Unit>(Unit.Default, user, Session: await RefreshAsync(scope, user!, session.Persistent, session.Mfa, token));
        }, cancellationToken);

        return await CompleteAsync(result);
    }

    public async Task<Either<Exception, Unit>> RequestPasswordResetAsync(string userNameOrEmail, CancellationToken cancellationToken)
    {
        if (!operations.TryAcquire())
            return new IamRateLimitExceededException();

        var result = await operations.RunAsync("iam.account.request-password-reset", async (scope, token) =>
        {
            var user = await scope.ReloadAsync(await FindByNameOrEmailAsync(scope, userNameOrEmail), token);
            if (user is null || user.IsDeactivated || string.IsNullOrEmpty(user.Email))
            {
                scope.Deny("password.reset-requested", user, user is null ? "unknown-account" : "not-allowed");
                return new Outcome<string>(null);
            }

            var resetToken = await scope.Users.GeneratePasswordResetTokenAsync(user);
            scope.Record("password.reset-requested", user);
            return new Outcome<string>(resetToken, user);
        }, cancellationToken);

        return await result.MapAsync(async committed =>
        {
            if (committed.Value is { } resetToken)
                await SendAsync(committed.User!, resetToken);
            return Unit.Default;
        });
    }

    public async Task<Either<Exception, Unit>> ResetPasswordAsync(
        string userId, string token, string newPassword, CancellationToken cancellationToken)
    {
        if (!operations.TryAcquire())
            return new IamRateLimitExceededException();

        var result = await operations.RunAsync("iam.account.reset-password", async (scope, cancellation) =>
        {
            var user = string.IsNullOrEmpty(userId) ? null : await scope.FindAsync(userId, cancellation);
            if (user is null)
            {
                scope.Deny("password.reset-failed", null, "invalid-token");
                return new Outcome<Unit>(default, Errors: [nameof(IdentityErrorDescriber.InvalidToken)]);
            }

            var reset = await scope.Users.ResetPasswordAsync(user, token ?? "", newPassword ?? "");
            if (!reset.Succeeded)
                return await PolicyFailureAsync(scope, user, "password.reset-failed", reset, cancellation);

            scope.Record("password.reset", user);
            return new Outcome<Unit>(Unit.Default);
        }, cancellationToken);

        return await CompleteAsync(result);
    }

    public async Task<Either<Exception, MfaEnrollment>> BeginMfaEnrollmentAsync(
        string? authorizationCode, CancellationToken cancellationToken)
    {
        if (!operations.TryAcquire())
            return new IamRateLimitExceededException();
        if (await EnrollingAsync() is not { } enrolling)
            return NotSignedIn();

        const string failed = "mfa.enrollment-failed";
        var result = await operations.RunAsync("iam.account.begin-mfa-enrollment", async (scope, token) =>
        {
            var user = await scope.FindAsync(enrolling.UserId, token);
            if (await RefuseAsync(scope, user, failed) is { } refusal)
                return new Outcome<MfaEnrollment>(null, Errors: [refusal]);

            if (await IsInsufficientAsync(scope, user!, enrolling, token))
                return Refused<MfaEnrollment>(scope, user!, failed, "mfa-required", "NotSignedIn");

            var pending = enrolling.Session is null ? await IamMfaEnrollmentState.ReadAsync(scope, user!) : null;
            if (enrolling.Session is null && !await IsValidAsync(scope, user!, pending, enrolling.Ticket))
                return Refused<MfaEnrollment>(scope, user!, failed, "enrollment-expired", "EnrollmentExpired");

            if (await scope.Users.GetTwoFactorEnabledAsync(user!))
                return Refused<MfaEnrollment>(scope, user!, failed, "already-enrolled", "MfaAlreadyEnrolled");

            var authorized = false;
            if (await mfa.AppliesAsync(scope.Db, user!.Id, token))
            {
                authorized = await IsAuthorizedAsync(scope, user, authorizationCode);
                if (!authorized)
                {
                    await scope.CountFailureAsync(user);
                    return Refused<MfaEnrollment>(scope, user, failed, "enrollment-not-authorized", "EnrollmentNotAuthorized");
                }
            }

            // Changes the security stamp: sessions, reset tokens and authorization codes of the account stop working.
            IamAccountScope.Ensure(await scope.Users.ResetAuthenticatorKeyAsync(user));
            var key = (await scope.Users.GetAuthenticatorKeyAsync(user))!;
            var expires = pending?.ExpiresAt ?? operations.Clock.GetUtcNow() + options.Value.MfaEnrollmentLifetime;
            await new IamMfaEnrollmentState(
                    pending?.Ticket ?? "", await scope.Users.GetSecurityStampAsync(user), expires, authorized)
                .WriteAsync(scope, user);
            scope.Record("mfa.enrollment-started", user);

            var label = Uri.EscapeDataString(user.UserName!);
            return new Outcome<MfaEnrollment>(
                new MfaEnrollment(key, $"otpauth://totp/NEvo:{label}?secret={key}&issuer=NEvo&digits=6"), user,
                Session: enrolling.Session is { } session
                    ? await RefreshAsync(scope, user, session.Persistent, session.Mfa, token)
                    : null);
        }, cancellationToken);

        return await CompleteAsync(result);
    }

    public async Task<Either<Exception, IReadOnlyList<string>>> CompleteMfaEnrollmentAsync(string code, CancellationToken cancellationToken)
    {
        if (!operations.TryAcquire())
            return new IamRateLimitExceededException();
        if (await EnrollingAsync() is not { } enrolling)
            return NotSignedIn();

        const string failed = "mfa.enrollment-failed";
        var result = await operations.RunAsync("iam.account.complete-mfa-enrollment", async (scope, token) =>
        {
            var user = await scope.FindAsync(enrolling.UserId, token);
            if (await RefuseAsync(scope, user, failed) is { } refusal)
                return new Outcome<IReadOnlyList<string>>(null, Errors: [refusal]);

            if (await IsInsufficientAsync(scope, user!, enrolling, token))
                return Refused<IReadOnlyList<string>>(scope, user!, failed, "mfa-required", "NotSignedIn");

            var pending = await IamMfaEnrollmentState.ReadAsync(scope, user!);
            if (await scope.Users.GetTwoFactorEnabledAsync(user!)
                || !await IsValidAsync(scope, user!, pending, enrolling.Ticket)
                || (!pending!.Authorized && await mfa.AppliesAsync(scope.Db, user!.Id, token)))
            {
                return Refused<IReadOnlyList<string>>(scope, user!, failed, "enrollment-expired", "EnrollmentExpired");
            }

            if (!await IamSecondFactor.VerifyTotpAsync(scope, user!, code ?? ""))
            {
                await scope.CountFailureAsync(user!);
                return Refused<IReadOnlyList<string>>(scope, user!, failed, "invalid-code", "InvalidCode");
            }

            IamAccountScope.Ensure(await scope.Users.SetTwoFactorEnabledAsync(user!, true));
            var codes = (await scope.Users.GenerateNewTwoFactorRecoveryCodesAsync(user!, RecoveryCodes))!.ToArray();
            await IamMfaEnrollmentState.CompleteAsync(scope, user!);
            IamAccountScope.Ensure(await scope.Users.ResetAccessFailedCountAsync(user!));
            scope.Record("mfa.enrolled", user);
            return new Outcome<IReadOnlyList<string>>(codes, user,
                Session: enrolling.Session is { } session
                    ? await RefreshAsync(scope, user!, session.Persistent, usedMfa: true, token)
                    : null);
        }, cancellationToken);

        // The enrollment cookie never becomes a session: its owner signs in again, with the second factor.
        return await CompleteAsync(result, enrolling.Session is null
            ? () => operations.Http.SignOutAsync(IamMfaEnrollmentScheme.Name)
            : null);
    }

    public async Task<Either<Exception, Unit>> RemoveMfaAsync(string code, CancellationToken cancellationToken)
    {
        if (!operations.TryAcquire())
            return new IamRateLimitExceededException();
        if (await operations.SessionAsync() is not { } session)
            return NotSignedIn();

        const string failed = "mfa.removal-failed";
        var result = await operations.RunAsync("iam.account.remove-mfa", async (scope, token) =>
        {
            var user = await scope.FindAsync(session.UserId, token);
            if (await RefuseAsync(scope, user, failed) is { } refusal)
                return new Outcome<Unit>(default, Errors: [refusal]);

            if (!await scope.Users.GetTwoFactorEnabledAsync(user!))
                return Refused<Unit>(scope, user!, failed, "not-enrolled", "MfaNotEnrolled");

            if (!await IamSecondFactor.VerifyAsync(scope, user!, code ?? ""))
            {
                await scope.CountFailureAsync(user!);
                return Refused<Unit>(scope, user!, failed, "invalid-code", "InvalidCode");
            }

            IamAccountScope.Ensure(await scope.Users.SetTwoFactorEnabledAsync(user!, false));
            IamAccountScope.Ensure(await scope.Users.ResetAuthenticatorKeyAsync(user!));
            await scope.Users.GenerateNewTwoFactorRecoveryCodesAsync(user!, 0);
            IamAccountScope.Ensure(await scope.Users.ResetAccessFailedCountAsync(user!));
            scope.Record("mfa.removed", user);
            // The new session has no second factor, whatever the one that removed it used.
            return new Outcome<Unit>(Unit.Default, user,
                Session: await RefreshAsync(scope, user!, session.Persistent, usedMfa: false, token));
        }, cancellationToken);

        return await CompleteAsync(result);
    }

    private async Task<Enrolling?> EnrollingAsync()
    {
        var session = await operations.SessionAsync();
        var cookie = await operations.Http.AuthenticateAsync(IamMfaEnrollmentScheme.Name);
        var userId = cookie.Principal?.FindFirstValue(IamMfaEnrollmentScheme.UserClaim);
        var ticket = cookie.Principal?.FindFirstValue(IamMfaEnrollmentScheme.TicketClaim);

        // The enrollment cookie of another account is the later password proof: the session does not stand in for it.
        if (session is not null && (userId is null || userId == session.UserId))
            return new Enrolling(session.UserId, "", session);
        return userId is null || ticket is null ? null : new Enrolling(userId, ticket, null);
    }

    /// <summary>The MFA rule, evaluated on the state the operation is about to commit.</summary>
    private async Task<Refresh> RefreshAsync(
        IamAccountScope scope, IamUser user, bool persistent, bool usedMfa, CancellationToken cancellationToken)
        => new(persistent, usedMfa, usedMfa || !await mfa.AppliesAsync(scope.Db, user.Id, cancellationToken));

    /// <summary>
    /// A session without a second factor of an account that needs one does not enroll it: that takes the enrollment cookie.
    /// </summary>
    private async Task<bool> IsInsufficientAsync(
        IamAccountScope scope, IamUser user, Enrolling enrolling, CancellationToken cancellationToken)
        => enrolling.Session is { Mfa: false } && await mfa.AppliesAsync(scope.Db, user.Id, cancellationToken);

    /// <summary>The pending enrollment is this caller's, unexpired and for the current security stamp.</summary>
    private async Task<bool> IsValidAsync(IamAccountScope scope, IamUser user, IamMfaEnrollmentState? pending, string ticket)
        => pending is not null
           && pending.Ticket == (ticket.Length == 0 ? "" : IamAccountOperations.Hash(ticket))
           && pending.ExpiresAt > operations.Clock.GetUtcNow()
           && pending.Stamp == await scope.Users.GetSecurityStampAsync(user);

    /// <summary>A code of <see cref="IIamMfaEnrollmentAuthorization"/>, or the bootstrap code for the first enrollment.</summary>
    private async Task<bool> IsAuthorizedAsync(IamAccountScope scope, IamUser user, string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return false;
        code = code.Trim();

        if (await scope.Users.VerifyUserTokenAsync(
                user, IamMfaEnrollmentTokenProvider.ProviderName, IamMfaEnrollmentTokenProvider.Purpose, code))
        {
            return true;
        }

        return options.Value.BootstrapMfaEnrollmentCode is { Length: > 0 } bootstrap
               && iamOptions.Value.BootstrapAdministratorSubject == "user:" + user.Id
               && CryptographicOperations.FixedTimeEquals(
                   SHA256.HashData(Encoding.UTF8.GetBytes(code)), SHA256.HashData(Encoding.UTF8.GetBytes(bootstrap)))
               && !await IamMfaEnrollmentState.WasEnrolledAsync(scope, user);
    }

    private static async Task<string?> RefuseAsync(IamAccountScope scope, IamUser? user, string action)
    {
        var reason = user is null || !await scope.CanSignInAsync(user) ? "NotAllowed"
            : await scope.Users.IsLockedOutAsync(user) ? "LockedOut"
            : null;
        if (reason is not null)
            scope.Deny(action, user, reason == "LockedOut" ? "locked-out" : "not-allowed");
        return reason;
    }

    private static Outcome<T> Refused<T>(IamAccountScope scope, IamUser user, string action, string reason, string error)
    {
        scope.Deny(action, user, reason);
        return new Outcome<T>(default, Errors: [error]);
    }

    /// <summary>Identity rejected the new password or the token: the entity it changed in memory is discarded, not saved.</summary>
    private static async Task<Outcome<Unit>> PolicyFailureAsync(
        IamAccountScope scope, IamUser user, string action, IdentityResult result, CancellationToken cancellationToken)
    {
        await scope.ReloadAsync(user, cancellationToken);
        var errors = result.Errors.Select(e => e.Code).ToArray();
        scope.Deny(action, user, errors.Contains(nameof(IdentityErrorDescriber.InvalidToken)) ? "invalid-token" : "validation");
        return new Outcome<Unit>(default, Errors: errors);
    }

    /// <summary>The one place self-service writes cookies, after the commit.</summary>
    private async Task<Either<Exception, T>> CompleteAsync<T>(Either<Exception, Outcome<T>> result, Func<Task>? afterCommit = null)
        => await result.BindAsync(async committed =>
        {
            if (committed.Errors is { } errors)
                return new IamAccountOperationException(errors);
            if (committed.Session is { Allowed: true } refresh)
                await operations.SignInAsync(committed.User!, refresh.Persistent, refresh.Mfa);
            else if (committed.Session is not null)
                await operations.Http.SignOutAsync(IdentityConstants.ApplicationScheme);
            if (afterCommit is not null)
                await afterCommit();
            return (Either<Exception, T>)committed.Value!;
        });

    private static IamAccountOperationException NotSignedIn() => new("NotSignedIn");

    private static async Task<IamUser?> FindByNameOrEmailAsync(IamAccountScope scope, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (await scope.Users.FindByNameAsync(value) is { } byName)
            return byName;

        try
        {
            return await scope.Users.FindByEmailAsync(value);
        }
        catch (InvalidOperationException)
        {
            // Several accounts share the address: none of them is chosen.
            return null;
        }
    }

    private async Task SendAsync(IamUser user, string resetToken)
    {
        var sender = operations.Http.RequestServices.GetService<IEmailSender<IamUser>>();
        if (sender is null)
        {
            logger.LogError("A password reset was requested but no IEmailSender<IamUser> is registered; nothing was sent.");
            return;
        }

        try
        {
            await sender.SendPasswordResetCodeAsync(user, user.Email!, resetToken);
        }
        catch (Exception exception)
        {
            // Not the caller's result: a failure would tell that the account exists. The token is not logged.
            logger.LogError(exception, "Sending a password reset to account {UserId} failed.", user.Id);
        }
    }
}

internal sealed class IamMfaEnrollmentAuthorization(IamAccountOperations operations) : IIamMfaEnrollmentAuthorization
{
    public Task<Either<Exception, string>> CreateCodeAsync(string userId, CancellationToken cancellationToken)
        => operations.RunAsync("iam.account.authorize-mfa-enrollment", async (scope, token) =>
        {
            var user = await scope.FindAsync(userId, token) ?? throw new IamAccountOperationException("UserNotFound");
            var code = await scope.Users.GenerateUserTokenAsync(
                user, IamMfaEnrollmentTokenProvider.ProviderName, IamMfaEnrollmentTokenProvider.Purpose);
            scope.Log.Record(new NEvo.Audit.AuditEvent("mfa.enrollment-authorized", "user:" + user.Id));
            return code;
        }, cancellationToken);
}
