using LanguageExt;
using NEvo.Ddd;
using static LanguageExt.Prelude;

namespace Shop.Wallets.Domain;

public readonly record struct WalletId(Guid Value) : ITypedId<WalletId, Guid>
{
    public static WalletId From(Guid value) => new(value);
    public override string ToString() => Value.ToString();
}

public static class WalletRefusals
{
    public static readonly Refusal CurrencyMismatch = new("money.currency-mismatch", "The currencies differ.");
    public static readonly Refusal InsufficientFunds = new("wallet.insufficient-funds", "There is not enough money in the wallet.");
    public static readonly Refusal SameWallet = new("wallet.same-wallet", "A wallet cannot pay itself.");
    public static readonly Refusal WithoutBranch = new("wallet.without-branch", "A wallet belongs to a branch.");
}

public sealed class Wallet : IAggregateRoot<WalletId>
{
    // For persistence.
    private Wallet()
    {
    }

    public WalletId Id { get; private set; }

    public Guid BranchId { get; private set; }

    public Money Balance { get; private set; } = null!;

    // Advances with every change of the balance. A change that was decided on an older version is not saved.
    public int Version { get; private set; }

    // Factory: the only way to a new wallet, so that there is no invalid one. A static method is enough here; a factory
    // class is worth it when making the object needs services or other data.
    public static Either<Refusal, Wallet> Open(WalletId id, Guid branchId, Money openingBalance)
    {
        if (branchId == Guid.Empty)
        {
            return WalletRefusals.WithoutBranch;
        }

        return new Wallet { Id = id, BranchId = branchId, Balance = openingBalance };
    }

    public Either<Refusal, Unit> Withdraw(Money amount)
    {
        if (amount.Currency != Balance.Currency)
        {
            return WalletRefusals.CurrencyMismatch;
        }

        if (amount.Amount > Balance.Amount)
        {
            return WalletRefusals.InsufficientFunds;
        }

        return Balance.Subtract(amount).Map(rest =>
        {
            Balance = rest;
            Version++;
            return unit;
        });
    }

    public Either<Refusal, Unit> Deposit(Money amount) =>
        Balance.Add(amount).Map(total =>
        {
            Balance = total;
            Version++;
            return unit;
        });
}
