using NEvo.Authorization;
using Shop.Wallets.Domain;

namespace Shop.Wallets.Authorization;

public sealed class WalletBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings) =>
        bindings.For<Wallet>().Dimension(WalletScopes.Branch, wallet => wallet.BranchId);
}
