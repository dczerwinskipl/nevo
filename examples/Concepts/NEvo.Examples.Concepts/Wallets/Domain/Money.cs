using LanguageExt;
using NEvo.Ddd;

namespace Shop.Wallets.Domain;

// Value object: a plain record. It can only be made valid, and two with the same values are equal.
public sealed record Money
{
    private Money(decimal amount, string currency)
    {
        Amount = amount;
        Currency = currency;
    }

    // No setters and no init: a "with" expression cannot get around the rules of Create.
    public decimal Amount { get; }

    public string Currency { get; }

    public static Either<Refusal, Money> Create(decimal amount, string currency)
    {
        if (amount < 0)
        {
            return new Refusal("money.negative", "An amount of money cannot be negative.");
        }

        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetter))
        {
            return new Refusal("money.currency-unknown", "A currency has a code of three letters.");
        }

        return new Money(amount, currency.ToUpperInvariant());
    }

    public Either<Refusal, Money> Add(Money other)
    {
        if (other.Currency != Currency)
        {
            return WalletRefusals.CurrencyMismatch;
        }

        return new Money(Amount + other.Amount, Currency);
    }

    public Either<Refusal, Money> Subtract(Money other)
    {
        if (other.Currency != Currency)
        {
            return WalletRefusals.CurrencyMismatch;
        }

        return Create(Amount - other.Amount, Currency);
    }

    /// <summary>The part of this amount, rounded to cents: a rate of 0.01 is one percent.</summary>
    public Money Share(decimal rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate);
        return new Money(Math.Round(Amount * rate, 2), Currency);
    }
}
