using NEvo.Authorization;

namespace Shop.Wallets.Authorization;

public static class WalletScopes
{
    public static readonly ScopeDimension<Guid> Branch = new("branch");
}
