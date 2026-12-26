using Microsoft.AspNetCore.Identity;

namespace NEvo.Iam.Identity;

/// <summary>
/// A locally managed account. There are no Identity roles: authority comes from NEvo.Iam. The token <c>sub</c> is <c>Id</c>.
/// </summary>
public sealed class IamUser : IdentityUser
{
    public IamUser()
    {
    }

    public IamUser(string userName)
        : base(userName)
    {
    }

    /// <summary>A deactivated account cannot sign in at the authorize endpoint and cannot obtain or refresh tokens.</summary>
    public bool IsDeactivated { get; set; }
}
