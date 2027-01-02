using FluentAssertions;
using FluentAssertions.LanguageExt;
using LanguageExt;
using NEvo.Ddd;
using Shop.Wallets.Domain;
using Shop.Wallets.Domain.Policies;
using Shop.Wallets.Domain.Services;
using Shop.Wallets.Persistence;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>The domain patterns of <c>examples/Concepts/NEvo.Examples.Concepts/Patterns</c>, without any host or store.</summary>
public sealed class DomainPatternExampleTests
{
    private static readonly Guid Branch = Guid.Parse("00000000-0000-0000-0000-0000000000b1");

    [Fact]
    public void Money_SameAmountAndCurrency_IsEqual()
    {
        // Arrange
        var lowerCase = Money.Create(5m, "eur");

        // Act
        var upperCase = Money.Create(5m, "EUR");

        // Assert
        upperCase.Should().BeRight().Which.Should().Be(Valid(lowerCase));
    }

    [Theory]
    [InlineData(-1, "EUR", "money.negative")]
    [InlineData(1, "EURO", "money.currency-unknown")]
    [InlineData(1, "123", "money.currency-unknown")]
    public void Money_InvalidValues_IsRefused(int amount, string currency, string code)
    {
        // Arrange
        var value = (decimal)amount;

        // Act
        var result = Money.Create(value, currency);

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be(code);
    }

    [Fact]
    public void Money_AddingAnotherCurrency_IsRefused()
    {
        // Arrange
        var euros = Euros(1m);

        // Act
        var result = euros.Add(Dollars(1m));

        // Assert
        result.Should().BeLeft().Which.Should().Be(WalletRefusals.CurrencyMismatch);
    }

    [Fact]
    public void WalletOpen_WithoutABranch_IsRefused()
    {
        // Arrange
        var branch = Guid.Empty;

        // Act
        var result = Wallet.Open(new WalletId(Guid.NewGuid()), branch, Euros(0m));

        // Assert
        result.Should().BeLeft().Which.Should().Be(WalletRefusals.WithoutBranch);
    }

    [Fact]
    public void OnePercentTransferFee_AnAmount_IsOnePercentInCents()
    {
        // Arrange
        var policy = new OnePercentTransferFee();

        // Act
        var fee = policy.FeeFor(Euros(12.34m));

        // Assert
        fee.Should().Be(Euros(0.12m));
    }

    [Fact]
    public void Transfer_EnoughMoney_MovesTheAmountAndThePayerPaysTheFee()
    {
        // Arrange
        var payer = AWallet(Euros(200m));
        var receiver = AWallet(Euros(1m));
        var transfer = new MoneyTransfer(new OnePercentTransferFee());

        // Act
        var result = transfer.Transfer(payer, receiver, Euros(100m));

        // Assert
        result.Should().BeRight();
        payer.Balance.Should().Be(Euros(99m));
        receiver.Balance.Should().Be(Euros(101m));
    }

    [Fact]
    public void Transfer_NotEnoughForTheFee_IsRefusedAndChangesNothing()
    {
        // Arrange
        var payer = AWallet(Euros(100m));
        var receiver = AWallet(Euros(0m));
        var transfer = new MoneyTransfer(new OnePercentTransferFee());

        // Act
        var result = transfer.Transfer(payer, receiver, Euros(100m));

        // Assert
        result.Should().BeLeft().Which.Should().Be(WalletRefusals.InsufficientFunds);
        payer.Balance.Should().Be(Euros(100m));
        receiver.Balance.Should().Be(Euros(0m));
    }

    [Fact]
    public void Transfer_ReceiverWithAnotherCurrency_IsRefusedAndChangesNothing()
    {
        // Arrange
        var payer = AWallet(Euros(100m));
        var receiver = AWallet(Dollars(0m));
        var transfer = new MoneyTransfer(new NoTransferFee());

        // Act
        var result = transfer.Transfer(payer, receiver, Euros(10m));

        // Assert
        result.Should().BeLeft().Which.Should().Be(WalletRefusals.CurrencyMismatch);
        payer.Balance.Should().Be(Euros(100m));
    }

    [Fact]
    public void Transfer_ToTheSameWallet_IsRefused()
    {
        // Arrange
        var wallet = AWallet(Euros(100m));
        var transfer = new MoneyTransfer(new NoTransferFee());

        // Act
        var result = transfer.Transfer(wallet, wallet, Euros(10m));

        // Assert
        result.Should().BeLeft().Which.Should().Be(WalletRefusals.SameWallet);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void HoldingAtLeast_AWalletWithTenEuros_MatchesUpToTen(int asked, bool expected)
    {
        // Arrange
        var wallet = AWallet(Euros(10m));
        var specification = WalletSpecifications.HoldingAtLeast(Euros(asked)).Compile();

        // Act
        var matches = specification(wallet);

        // Assert
        matches.Should().Be(expected);
    }

    private static Money Euros(decimal amount) => Valid(Money.Create(amount, "EUR"));

    private static Money Dollars(decimal amount) => Valid(Money.Create(amount, "USD"));

    private static Wallet AWallet(Money balance) => Valid(Wallet.Open(new WalletId(Guid.NewGuid()), Branch, balance));

    private static T Valid<T>(Either<Refusal, T> result) =>
        result.Match(Right: value => value, Left: refusal => throw new InvalidOperationException(refusal.Message));
}
