using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NEvo.Iam.Identity.Accounts;

// Identity's data-protection tokens with their own lifetimes, so that a host's other Identity tokens keep theirs. A token is bound
// to the account's security stamp.

internal sealed class IamPasswordResetTokenOptions : DataProtectionTokenProviderOptions;

internal sealed class IamMfaEnrollmentTokenOptions : DataProtectionTokenProviderOptions;

internal sealed class IamPasswordResetTokenProvider(
    IDataProtectionProvider protection, IOptions<IamPasswordResetTokenOptions> options,
    ILogger<DataProtectorTokenProvider<IamUser>> logger)
    : DataProtectorTokenProvider<IamUser>(protection, options, logger)
{
    public const string ProviderName = "IamPasswordReset";
}

internal sealed class IamMfaEnrollmentTokenProvider(
    IDataProtectionProvider protection, IOptions<IamMfaEnrollmentTokenOptions> options,
    ILogger<DataProtectorTokenProvider<IamUser>> logger)
    : DataProtectorTokenProvider<IamUser>(protection, options, logger)
{
    public const string ProviderName = "IamMfaEnrollment";

    public const string Purpose = "IamMfaEnrollment";
}
