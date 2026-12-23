using System.Security.Claims;
using LanguageExt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace NEvo.Iam.Identity.Accounts;

/// <summary>The sign-in commit contract of architecture §7b: state and audit commit first, cookies are written afterwards.</summary>
internal sealed class IamSignInService(
    IamAccountOperations operations, IamMfaRequirement mfa, IOptions<IamIdentityOptions> options, IamDummyPassword dummy)
    : IIamSignInService
{
    private sealed record Step(IamSignInResult Result, IamUser? User = null, string? Ticket = null);

    public async Task<Either<Exception, IamSignInResult>> PasswordSignInAsync(
        string userName, string password, bool persistent, CancellationToken cancellationToken)
    {
        if (!operations.TryAcquire())
            return new IamRateLimitExceededException();

        var step = await operations.RunAsync("iam.account.password-sign-in",
            (scope, token) => PasswordAsync(scope, userName, password ?? "", token), cancellationToken);

        return await step.MapAsync(async committed =>
        {
            switch (committed.Result)
            {
                case IamSignInResult.Succeeded:
                    await operations.SignInAsync(committed.User!, persistent, mfa: false);
                    break;
                case IamSignInResult.RequiresTwoFactor:
                    await operations.Http.SignInAsync(IdentityConstants.TwoFactorUserIdScheme, Challenge(committed.User!));
                    break;
                case IamSignInResult.MfaEnrollmentRequired:
                    // A session of this account from before it needed a second factor ends here.
                    if ((await operations.SessionAsync())?.UserId == committed.User!.Id)
                        await operations.Http.SignOutAsync(IdentityConstants.ApplicationScheme);
                    await operations.Http.SignInAsync(IamMfaEnrollmentScheme.Name, Enrollment(committed.User!, committed.Ticket!));
                    break;
            }

            return committed.Result;
        });
    }

    public async Task<Either<Exception, IamSignInResult>> TwoFactorSignInAsync(
        string code, bool persistent, CancellationToken cancellationToken)
    {
        if (!operations.TryAcquire())
            return new IamRateLimitExceededException();

        var challenge = await operations.Http.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
        var userId = challenge.Principal?.FindFirstValue(ClaimTypes.Name);
        var stamp = challenge.Principal?.FindFirstValue(StampClaim);

        var step = await operations.RunAsync("iam.account.two-factor-sign-in",
            (scope, token) => SecondFactorAsync(scope, userId, stamp, code ?? "", token), cancellationToken);

        return await step.MapAsync(async committed =>
        {
            if (committed.Result == IamSignInResult.Succeeded)
            {
                await operations.Http.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
                await operations.SignInAsync(committed.User!, persistent, mfa: true);
            }

            return committed.Result;
        });
    }

    public async Task<Either<Exception, Unit>> SignOutAsync(CancellationToken cancellationToken)
    {
        var session = await operations.SessionAsync();
        var result = await operations.RunAsync("iam.account.sign-out", async (scope, token) =>
        {
            if (session is not null && await scope.FindAsync(session.UserId, token) is { } user)
                scope.Record("authentication.signed-out", user);
            return Unit.Default;
        }, cancellationToken);

        return await result.MapAsync(async unit =>
        {
            await operations.Http.SignOutAsync(IdentityConstants.ApplicationScheme);
            await operations.Http.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
            await operations.Http.SignOutAsync(IamMfaEnrollmentScheme.Name);
            return unit;
        });
    }

    private async Task<Step> PasswordAsync(IamAccountScope scope, string userName, string password, CancellationToken cancellationToken)
    {
        var user = string.IsNullOrEmpty(userName)
            ? null
            : await scope.ReloadAsync(await scope.Users.FindByNameAsync(userName), cancellationToken);

        // Paths that check no password still pay for one, so the response time does not tell which accounts exist.
        if (user is null)
        {
            dummy.Verify(password);
            scope.Deny("authentication.failed", null, "unknown-account");
            return new Step(IamSignInResult.Failed);
        }

        if (await RejectAsync(scope, user) is { } rejected)
        {
            dummy.Verify(password);
            return rejected;
        }

        if (!await scope.Users.CheckPasswordAsync(user, password))
        {
            var locked = await scope.CountFailureAsync(user);
            scope.Deny("authentication.failed", user, "invalid-password");
            return new Step(locked ? IamSignInResult.LockedOut : IamSignInResult.Failed);
        }

        // The failure counter is reset only when the whole sign-in succeeds (§7f): the password alone gives no new attempts.
        if (await scope.Users.GetTwoFactorEnabledAsync(user))
        {
            scope.Record("authentication.mfa-required", user);
            return new Step(IamSignInResult.RequiresTwoFactor, user);
        }

        if (await mfa.AppliesAsync(scope.Db, user.Id, cancellationToken))
        {
            var ticket = IamMfaEnrollmentState.NewTicket();
            var expires = operations.Clock.GetUtcNow() + options.Value.MfaEnrollmentLifetime;
            await new IamMfaEnrollmentState(
                    IamAccountOperations.Hash(ticket), await scope.Users.GetSecurityStampAsync(user), expires, Authorized: false)
                .WriteAsync(scope, user);
            scope.Deny("authentication.mfa-enrollment-required", user, "mfa-enrollment-required");
            return new Step(IamSignInResult.MfaEnrollmentRequired, user, ticket);
        }

        IamAccountScope.Ensure(await scope.Users.ResetAccessFailedCountAsync(user));
        scope.Record("authentication.succeeded", user);
        return new Step(IamSignInResult.Succeeded, user);
    }

    private async Task<Step> SecondFactorAsync(
        IamAccountScope scope, string? userId, string? stamp, string code, CancellationToken cancellationToken)
    {
        var user = userId is null ? null : await scope.FindAsync(userId, cancellationToken);
        if (user is null || stamp != await scope.Users.GetSecurityStampAsync(user))
        {
            scope.Deny("authentication.rejected", null, "no-two-factor-challenge");
            return new Step(IamSignInResult.Failed);
        }

        if (await RejectAsync(scope, user) is { } rejected)
            return rejected;

        if (!await IamSecondFactor.VerifyAsync(scope, user, code))
        {
            var locked = await scope.CountFailureAsync(user);
            scope.Deny("authentication.failed", user, "invalid-code");
            return new Step(locked ? IamSignInResult.LockedOut : IamSignInResult.Failed);
        }

        IamAccountScope.Ensure(await scope.Users.ResetAccessFailedCountAsync(user));
        scope.Record("authentication.succeeded", user, IamMfaRule.Mfa);
        return new Step(IamSignInResult.Succeeded, user);
    }

    /// <summary>A locked out or not allowed account: no state change.</summary>
    private static async Task<Step?> RejectAsync(IamAccountScope scope, IamUser user)
    {
        if (await scope.Users.IsLockedOutAsync(user))
        {
            scope.Deny("authentication.rejected", user, "locked-out");
            return new Step(IamSignInResult.LockedOut);
        }

        if (!await scope.CanSignInAsync(user))
        {
            scope.Deny("authentication.rejected", user, "not-allowed");
            return new Step(IamSignInResult.NotAllowed);
        }

        return null;
    }

    private const string StampClaim = "nevo:two-factor:stamp";

    private static ClaimsPrincipal Challenge(IamUser user)
        => new(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, user.Id), new Claim(StampClaim, user.SecurityStamp!)], IdentityConstants.TwoFactorUserIdScheme));

    // No standard identifier claim: nothing that reads the current user can take this for a signed-in account.
    private static ClaimsPrincipal Enrollment(IamUser user, string ticket)
        => new(new ClaimsIdentity(
            [new Claim(IamMfaEnrollmentScheme.UserClaim, user.Id), new Claim(IamMfaEnrollmentScheme.TicketClaim, ticket)],
            IamMfaEnrollmentScheme.Name));
}

/// <summary>A TOTP code of the authenticator, or a recovery code, which is consumed and audited.</summary>
internal static class IamSecondFactor
{
    public static Task<bool> VerifyTotpAsync(IamAccountScope scope, IamUser user, string code)
        => scope.Users.VerifyTwoFactorTokenAsync(user, scope.Users.Options.Tokens.AuthenticatorTokenProvider,
            code.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal));

    public static async Task<bool> VerifyAsync(IamAccountScope scope, IamUser user, string code)
    {
        if (await VerifyTotpAsync(scope, user, code))
            return true;

        if (!(await scope.Users.RedeemTwoFactorRecoveryCodeAsync(user, code.Trim())).Succeeded)
            return false;

        scope.Record("authentication.recovery-code-used", user);
        return true;
    }
}

/// <summary>A password hash nobody knows, verified where no account's hash is.</summary>
internal sealed class IamDummyPassword
{
    private readonly PasswordHasher<IamUser> _hasher;
    private readonly string _hash;

    public IamDummyPassword(IOptions<PasswordHasherOptions> options)
    {
        _hasher = new PasswordHasher<IamUser>(options);
        _hash = _hasher.HashPassword(new IamUser(), Guid.NewGuid().ToString("N"));
    }

    public void Verify(string password) => _hasher.VerifyHashedPassword(new IamUser(), _hash, password);
}
