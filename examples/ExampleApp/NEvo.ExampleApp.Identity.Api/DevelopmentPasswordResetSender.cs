using Microsoft.AspNetCore.Identity;
using NEvo.Iam.Identity;

namespace NEvo.ExampleApp.Identity.Api;

/// <summary>
/// <b>Development only:</b> writes the reset link to the log when no mail server is configured. A production sender must queue the
/// message instead of sending it inside the request, so that the response time does not tell which accounts exist.
/// </summary>
internal sealed class DevelopmentPasswordResetSender(ILogger<DevelopmentPasswordResetSender> logger) : IEmailSender<IamUser>
{
    public Task SendPasswordResetCodeAsync(IamUser user, string email, string resetCode)
    {
        logger.LogWarning("Password reset link: {Link}",
            $"{IamLoginPaths.ResetPassword}?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(resetCode)}");
        return Task.CompletedTask;
    }

    public Task SendPasswordResetLinkAsync(IamUser user, string email, string resetLink) => throw new NotSupportedException();

    public Task SendConfirmationLinkAsync(IamUser user, string email, string confirmationLink) => throw new NotSupportedException();
}
