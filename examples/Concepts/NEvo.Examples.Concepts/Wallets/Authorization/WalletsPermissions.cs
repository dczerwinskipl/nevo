using NEvo.Authorization;

namespace Shop.Wallets.Authorization;

public sealed class ManageWallets : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("wallets.manage", "Manage wallets").InGroup("wallets").ScopedBy(WalletScopes.Branch);
}
