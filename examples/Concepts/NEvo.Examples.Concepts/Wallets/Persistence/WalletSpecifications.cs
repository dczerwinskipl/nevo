using Shop.Wallets.Domain;
using System.Linq.Expressions;

namespace Shop.Wallets.Persistence;

// Specification: a named condition of the application, as a plain expression. A query translates it to SQL.
public static class WalletSpecifications
{
    public static Expression<Func<Wallet, bool>> HoldingAtLeast(Money amount) =>
        wallet => wallet.Balance.Currency == amount.Currency && wallet.Balance.Amount >= amount.Amount;
}
