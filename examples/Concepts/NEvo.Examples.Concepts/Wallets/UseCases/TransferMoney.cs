using LanguageExt;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using Shop.Wallets.Authorization;
using Shop.Wallets.Domain;
using Shop.Wallets.Domain.Services;
using Shop.Wallets.Persistence;

namespace Shop.Wallets.UseCases;

// The application code around the patterns: load through the permission, let the domain decide, and let the transaction of
// the command store both wallets or neither.
[RequirePermission<ManageWallets>]
public sealed record TransferMoney(Guid PayerId, Guid ReceiverId, decimal Amount, string Currency) : Command;

public sealed class TransferMoneyHandler(IAuthorizer authorizer, WalletDbContext db, MoneyTransfer transfer)
    : ICommandHandler<TransferMoney>
{
    // The command carries plain values, which every transport can read. The handler makes the value object of them.
    public Task<Either<Exception, Unit>> HandleAsync(TransferMoney command, IMessageContext context, CancellationToken ct) =>
        Money.Create(command.Amount, command.Currency)
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(amount => TransferAsync(command, amount, ct));

    private Task<Either<Exception, Unit>> TransferAsync(TransferMoney command, Money amount, CancellationToken ct) =>
        authorizer.LoadForChangeAsync(db, new WalletId(command.PayerId), ct)
            .BindAsync(payer => PayAsync(payer, new WalletId(command.ReceiverId), amount, ct));

    private Task<Either<Exception, Unit>> PayAsync(Wallet payer, WalletId receiverId, Money amount, CancellationToken ct) =>
        authorizer.LoadForChangeAsync(db, receiverId, ct)
            .BindAsync(receiver => transfer.Transfer(payer, receiver, amount)
                .MapLeft(RefusalExtensions.ToException));
}
