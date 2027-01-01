using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using Shop.Refunds;
using static LanguageExt.Prelude;

namespace Shop.Accounts;

public sealed class AccountEntry
{
    public Guid Id { get; init; }
    public Guid ShopId { get; init; }
    public Guid OrderId { get; init; }
    public decimal Amount { get; init; }
}

public sealed class RecordApprovedRefundAccountEntryHandler(RefundsDbContext db) : IEventHandler<RefundApproved>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        RefundApproved message, IMessageContext context, CancellationToken cancellationToken)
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

public static class AccountsModule
{
    public static IServiceCollection AddAccounts(this IServiceCollection services)
    {
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
            o.Handlers.Add(typeof(RecordApprovedRefundAccountEntryHandler)));

        return services;
    }
}
