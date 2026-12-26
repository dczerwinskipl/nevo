using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NEvo.Iam.Identity.Accounts;

/// <summary>
/// Identity's security stamp validation with the MFA rule (architecture §7f): at
/// <see cref="SecurityStampValidatorOptions.ValidationInterval"/> a session without a second factor is rejected, and its cookie
/// removed, when the account now needs one. A failure to read the access fails the request.
/// </summary>
internal sealed class IamSecurityStampValidator(
    IOptions<SecurityStampValidatorOptions> options,
    SignInManager<IamUser> signInManager,
    ILoggerFactory logger,
    IamMfaRequirement mfa,
    IDbContextFactory<IamDbContext> contexts)
    : SecurityStampValidator<IamUser>(options, signInManager, logger)
{
    protected override async Task<IamUser?> VerifySecurityStamp(ClaimsPrincipal? principal)
    {
        var user = await base.VerifySecurityStamp(principal);
        if (user is null || IamMfaRule.Proved(principal))
            return user;

        var cancellationToken = SignInManager.Context.RequestAborted;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await mfa.AppliesAsync(db, user.Id, cancellationToken) ? null : user;
    }
}
