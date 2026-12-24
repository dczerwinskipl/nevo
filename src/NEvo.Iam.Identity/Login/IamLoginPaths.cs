namespace NEvo.Iam.Identity;

/// <summary>The pages of <c>MapNevoIamLogin</c>.</summary>
public static class IamLoginPaths
{
    public const string Login = "/Account/Login";
    public const string TwoFactor = "/Account/TwoFactor";
    public const string ForgotPassword = "/Account/ForgotPassword";

    /// <summary>The target of a password reset message, with the query parameters <c>userId</c> and <c>token</c>.</summary>
    public const string ResetPassword = "/Account/ResetPassword";

    public const string Mfa = "/Account/Mfa";
    public const string MfaConfirm = "/Account/Mfa/Confirm";
}
