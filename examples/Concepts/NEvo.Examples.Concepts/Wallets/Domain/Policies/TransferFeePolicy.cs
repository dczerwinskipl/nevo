namespace Shop.Wallets.Domain.Policies;

// Domain policy: a rule that varies, as a plain interface. The host chooses which one applies.
public interface ITransferFeePolicy
{
    Money FeeFor(Money amount);
}

public sealed class NoTransferFee : ITransferFeePolicy
{
    public Money FeeFor(Money amount) => amount.Share(0m);
}

public sealed class OnePercentTransferFee : ITransferFeePolicy
{
    public Money FeeFor(Money amount) => amount.Share(0.01m);
}
