using LanguageExt;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Operations;
using static LanguageExt.Prelude;

namespace Shop.Refunds;

public sealed record ApprovedRefund(Guid Version);

[RequirePermission<ApproveRefunds>]
public sealed record ApproveRefund(
    Guid ShopId,
    Guid OrderId,
    decimal Amount,
    Guid Version,
    Guid OperationId) : Command<ApprovedRefund>, IRepeatableMessage;

public sealed record RefundApproved(Guid ShopId, Guid OrderId, decimal Amount) : Event;

[Audited("refunds.approve")]
public sealed class ApproveRefundHandler(
    RefundsDbContext db,
    IAuthorizer authorizer,
    IEventPublisher events,
    IAuditLog audit) : ICommandHandler<ApproveRefund, ApprovedRefund>
{
    public Task<Either<Exception, ApprovedRefund>> HandleAsync(
        ApproveRefund command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.For<ApproveRefunds>().Query(db.Orders)
            .Where(x => x.ShopId == command.ShopId && x.Id == command.OrderId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new RefundOrderNotFoundException(command.OrderId))
            .BindAsync(order => db.RequireVersion(order, command.Version)
                .Bind(current => current.ApproveRefund(command.Amount).Map(_ => current))
                .BindAsync(async current =>
                {
                    audit.Record(new AuditEvent("refund.approved", Target: $"order:{current.Id}"));
                    await db.SaveChangesAsync(cancellationToken);

                    var published = await events.PublishAsync(
                        new RefundApproved(current.ShopId, current.Id, command.Amount),
                        cancellationToken);

                    return published.Map(_ => new ApprovedRefund(db.VersionOf(current)));
                }));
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
