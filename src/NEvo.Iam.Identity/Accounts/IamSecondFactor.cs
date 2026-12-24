namespace NEvo.Iam.Identity.Accounts;

internal enum IamCodeResult
{
    Accepted,
    Invalid,

    /// <summary>A valid code of the authenticator that was accepted before, or an earlier one than the last accepted.</summary>
    AlreadyUsed
}

/// <summary>A TOTP code of the authenticator, or a recovery code. Either is accepted once.</summary>
internal static class IamSecondFactor
{
    public static async Task<IamCodeResult> VerifyTotpAsync(IamAccountScope scope, IamUser user, string code)
    {
        var digits = code.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        return await scope.Users.VerifyTwoFactorTokenAsync(user, scope.Users.Options.Tokens.AuthenticatorTokenProvider, digits)
            ? await IamTotpStep.UseAsync(scope, user, digits)
            : IamCodeResult.Invalid;
    }

    /// <summary>A used recovery code is audited.</summary>
    public static async Task<IamCodeResult> VerifyAsync(IamAccountScope scope, IamUser user, string code)
    {
        var totp = await VerifyTotpAsync(scope, user, code);
        if (totp != IamCodeResult.Invalid)
            return totp;

        if (!(await scope.Users.RedeemTwoFactorRecoveryCodeAsync(user, code.Trim())).Succeeded)
            return IamCodeResult.Invalid;

        scope.Record("authentication.recovery-code-used", user);
        return IamCodeResult.Accepted;
    }

    /// <summary>
    /// The audit reason of a refused code. Only a wrong code counts towards the lockout: sending a form twice is no guess, and the
    /// caller gets the same answer for both.
    /// </summary>
    public static async Task<(string Reason, bool LockedOut)> RefuseAsync(IamAccountScope scope, IamUser user, IamCodeResult result)
        => result == IamCodeResult.AlreadyUsed
            ? ("code-already-used", false)
            : ("invalid-code", await scope.CountFailureAsync(user));
}
