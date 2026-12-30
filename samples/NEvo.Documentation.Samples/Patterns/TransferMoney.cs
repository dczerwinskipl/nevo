using LanguageExt;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;

namespace Shop.Wallets;

// The application code around the patterns: load through the permission, let the domain decide, and let the transaction of
// the command store both wallets or neither.
[RequirePermission<ManageWallets>]
public sealed record TransferMoney(Guid PayerId, Guid ReceiverId, Money Amount) : Command;

public sealed class TransferMoneyHandler(IAuthorizer authorizer, WalletDbContext db, MoneyTransfer transfer)
    : ICommandHandler<TransferMoney>
{
    public Task<Either<Exception, Unit>> HandleAsync(TransferMoney command, IMessageContext context, CancellationToken ct) =>
        authorizer.LoadForChangeAsync(db, new WalletId(command.PayerId), ct)
            .BindAsync(payer => PayAsync(payer, command, ct));

    private Task<Either<Exception, Unit>> PayAsync(Wallet payer, TransferMoney command, CancellationToken ct) =>
        authorizer.LoadForChangeAsync(db, new WalletId(command.ReceiverId), ct)
            .BindAsync(receiver => transfer.Transfer(payer, receiver, command.Amount)
                .MapLeft(RefusalExtensions.ToException));
}
