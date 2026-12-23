using NEvo.Authorization;

namespace NEvo.Iam.Identity;

/// <summary>Lists and reads accounts (<c>iam.accounts.read</c>). IAM management permission, unscoped.</summary>
public sealed class ReadAccounts : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.accounts.read", "Read accounts").InGroup("IAM");
}

/// <summary>Manages accounts, their credentials and sessions (<c>iam.accounts.manage</c>). IAM management permission, unscoped.</summary>
public sealed class ManageAccounts : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.accounts.manage", "Manage accounts").InGroup("IAM");
}

/// <summary>
/// Lists and manages OAuth clients (<c>iam.clients.manage</c>). IAM management permission, unscoped. Its holder chooses among
/// the redirect destinations the host trusts (<see cref="IamIdentityOptions.TrustedRedirectUris"/>), not new ones.
/// </summary>
public sealed class ManageClients : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.clients.manage", "Manage OAuth clients").InGroup("IAM");
}
