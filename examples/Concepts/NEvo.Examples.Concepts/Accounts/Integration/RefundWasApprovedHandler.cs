using LanguageExt;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using Shop.Accounts.Domain;
using Shop.Accounts.Persistence;
using Shop.Refunds.Contracts;
using static LanguageExt.Prelude;

namespace Shop.Accounts.Integration;

/// <summary>Accounts know of Refunds only what its contracts say.</summary>
public sealed class RefundWasApprovedHandler(AccountsDbContext db) : IEventHandler<RefundWasApproved>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        RefundWasApproved message, IMessageContext context, CancellationToken cancellationToken)
    {
        db.AccountEntries.Add(new AccountEntry
        {
            Id = Guid.NewGuid(),
            ShopId = message.ShopId,
            OrderId = message.OrderId,
            Amount = message.Amount
        });
        await db.SaveChangesAsync(cancellationToken);
        return unit;
    }
}
