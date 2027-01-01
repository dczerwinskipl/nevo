using LanguageExt;
using NEvo.Ddd;
using Shop.Wallets.Domain.Policies;

namespace Shop.Wallets.Domain.Services;

// Domain service: a rule that concerns two aggregates and belongs to neither. A plain class without state of its own.
public sealed class MoneyTransfer(ITransferFeePolicy fees)
{
    /// <summary>The payer pays the fee on top of the amount. A refused transfer changes neither wallet.</summary>
    public Either<Refusal, Unit> Transfer(Wallet payer, Wallet receiver, Money amount)
    {
        if (payer.Id == receiver.Id)
        {
            return WalletRefusals.SameWallet;
        }

        // Checked before the withdrawal, so that the deposit cannot fail after it.
        if (receiver.Balance.Currency != amount.Currency)
        {
            return WalletRefusals.CurrencyMismatch;
        }

        return amount.Add(fees.FeeFor(amount))
            .Bind(payer.Withdraw)
            .Bind(_ => receiver.Deposit(amount));
    }
}
