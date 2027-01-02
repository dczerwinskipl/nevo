using FluentAssertions;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Ddd;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Wallets;
using Shop.Wallets.Authorization;
using Shop.Wallets.Domain;
using Shop.Wallets.Domain.Policies;
using Shop.Wallets.Domain.Services;
using Shop.Wallets.Persistence;
using Shop.Wallets.UseCases;
using System.Text.Json;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>The repository queries and the command of the wallet examples on SQLite. Anna manages wallets of one branch.</summary>
public sealed class WalletRepositoryExampleTests : IAsyncLifetime
{
    private static readonly Guid OwnBranch = Guid.Parse("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid OtherBranch = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False");
    private readonly WalletId _payer = new(Guid.NewGuid());
    private readonly WalletId _receiver = new(Guid.NewGuid());
    private readonly WalletId _foreign = new(Guid.NewGuid());
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        await _keeper.OpenAsync();
        var builder = WebApplication.CreateBuilder();
        var services = builder.Services;
        services.AddDbContext<WalletDbContext>(o => o.UseSqlite(_keeper.ConnectionString));
        services.AddEntityFrameworkTransactions<WalletDbContext>();
        services.AddMessages();
        services.AddCommands();
        services.AddTransactionalMessaging();
        services.AddNevoAuthorization(auth => auth
            .AddPermission<ManageWallets>()
            .AddScopeBindings<WalletBindings>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .UseLocalRoles(roles =>
            {
                roles.Role("teller").Grants<ManageWallets>();
                roles.Assign(new Principal(PrincipalKind.User, "anna"), "teller", a => a.Scope(WalletScopes.Branch, OwnBranch));
            }));
        services.AddSingleton<ITransferFeePolicy, NoTransferFee>();
        services.AddWallets();
        _app = builder.Build();

        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WalletDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Wallets.AddRange(AWallet(_payer, OwnBranch, 50m), AWallet(_receiver, OwnBranch, 5m), AWallet(_foreign, OtherBranch, 100m));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task LoadForChange_WalletOfAnotherBranch_IsNotFound()
    {
        // Arrange
        using var anna = AsAnna();
        await using var scope = _app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;

        // Act
        var result = await services.GetRequiredService<IAuthorizer>()
            .LoadForChangeAsync(services.GetRequiredService<WalletDbContext>(), _foreign, default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<WalletNotFoundException>();
    }

    [Fact]
    public async Task FindHoldingAtLeast_WalletsOfTwoBranches_ReturnsOnlyOwnMatchingWallets()
    {
        // Arrange
        using var anna = AsAnna();
        await using var scope = _app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;

        // Act
        var result = await services.GetRequiredService<IAuthorizer>()
            .FindHoldingAtLeastAsync(services.GetRequiredService<WalletDbContext>(), Euros(10m), default);

        // Assert
        result.Should().BeRight().Which.Select(wallet => wallet.Id).Should().Equal(_payer);
    }

    [Fact]
    public async Task TransferMoney_EnoughMoney_StoresBothWallets()
    {
        // Arrange
        using var anna = AsAnna();
        var command = new TransferMoney(_payer.Value, _receiver.Value, 20m, "EUR");

        // Act
        var result = await DispatchAsync(command);

        // Assert
        result.Should().BeRight();
        (await BalanceOfAsync(_payer)).Should().Be(Euros(30m));
        (await BalanceOfAsync(_receiver)).Should().Be(Euros(25m));
    }

    [Fact]
    public async Task TransferMoney_NotEnoughMoney_IsRefusedAndStoresNothing()
    {
        // Arrange
        using var anna = AsAnna();
        var command = new TransferMoney(_payer.Value, _receiver.Value, 60m, "EUR");

        // Act
        var result = await DispatchAsync(command);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>();
        (await BalanceOfAsync(_payer)).Should().Be(Euros(50m));
        (await BalanceOfAsync(_receiver)).Should().Be(Euros(5m));
    }

    [Fact]
    public async Task TransferMoney_UnknownCurrency_IsRefused()
    {
        // Arrange
        using var anna = AsAnna();
        var command = new TransferMoney(_payer.Value, _receiver.Value, 20m, "123");

        // Act
        var result = await DispatchAsync(command);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("money.currency-unknown");
    }

    [Fact]
    public void TransferMoney_WrittenAsJson_IsReadBack()
    {
        // Arrange
        var command = new TransferMoney(_payer.Value, _receiver.Value, 20m, "EUR");

        // Act
        var read = JsonSerializer.Deserialize<TransferMoney>(JsonSerializer.Serialize(command));

        // Assert
        read.Should().Be(command);
    }

    [Fact]
    public async Task SaveChanges_WalletPaidFromMeanwhile_IsRefusedAndKeepsTheFirstPayment()
    {
        // Arrange
        await using var firstScope = _app.Services.CreateAsyncScope();
        await using var secondScope = _app.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<WalletDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<WalletDbContext>();
        var transfer = new MoneyTransfer(new NoTransferFee());
        var payerOfFirst = await first.Wallets.SingleAsync(w => w.Id == _payer);
        var payerOfSecond = await second.Wallets.SingleAsync(w => w.Id == _payer);
        transfer.Transfer(payerOfFirst, await first.Wallets.SingleAsync(w => w.Id == _receiver), Euros(40m)).Should().BeRight();
        transfer.Transfer(payerOfSecond, await second.Wallets.SingleAsync(w => w.Id == _foreign), Euros(40m)).Should().BeRight();
        await first.SaveChangesAsync();

        // Act
        var save = () => second.SaveChangesAsync();

        // Assert
        await save.Should().ThrowAsync<DbUpdateConcurrencyException>();
        (await BalanceOfAsync(_payer)).Should().Be(Euros(10m));
        (await BalanceOfAsync(_receiver)).Should().Be(Euros(45m));
        (await BalanceOfAsync(_foreign)).Should().Be(Euros(100m));
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        await _keeper.DisposeAsync();
    }

    private IDisposable AsAnna() => _app.Services.GetRequiredService<IExecutionIdentityScope>()
        .Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "anna")));

    private async Task<Either<Exception, Unit>> DispatchAsync(TransferMoney command)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, default);
    }

    private async Task<Money> BalanceOfAsync(WalletId id)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var wallet = await scope.ServiceProvider.GetRequiredService<WalletDbContext>().Wallets.SingleAsync(w => w.Id == id);
        return wallet.Balance;
    }

    private static Money Euros(decimal amount) => Valid(Money.Create(amount, "EUR"));

    private static Wallet AWallet(WalletId id, Guid branch, decimal balance) => Valid(Wallet.Open(id, branch, Euros(balance)));

    private static T Valid<T>(Either<Refusal, T> result) =>
        result.Match(Right: value => value, Left: refusal => throw new InvalidOperationException(refusal.Message));
}
