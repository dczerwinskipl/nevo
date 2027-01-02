using LanguageExt;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Operations;
using Shop.Refunds.Authorization;
using Shop.Refunds.Domain;
using Shop.Refunds.Persistence;

namespace Shop.Refunds.UseCases;

public sealed record ApprovedRefund(Guid Version);

[RequirePermission<ApproveRefunds>]
public sealed record ApproveRefund(
    Guid ShopId,
    Guid OrderId,
    decimal Amount,
    Guid Version,
    Guid OperationId) : Command<ApprovedRefund>, IRepeatableMessage;

public sealed class RefundOrderNotFoundException(Guid orderId)
    : ResourceNotFoundException($"Order '{orderId}' was not found.");

[Audited("refunds.approve")]
public sealed class ApproveRefundHandler(
    RefundsDbContext db,
    IAuthorizer authorizer,
    IDomainEventDispatcher domainEvents,
    IAuditLog audit) : ICommandHandler<ApproveRefund, ApprovedRefund>
{
    public Task<Either<Exception, ApprovedRefund>> HandleAsync(
        ApproveRefund command, IMessageContext context, CancellationToken cancellationToken) =>
        // The shop on the command is a claim of the caller: the read is scoped and filtered by both ids.
        authorizer.For<ApproveRefunds>().Query(db.Orders)
            .Where(x => x.ShopId == command.ShopId && x.Id == command.OrderId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new RefundOrderNotFoundException(command.OrderId))
            .BindAsync(order => db.RequireVersion(order, command.Version))
            .BindAsync(order => order.ApproveRefund(command.Amount)
                .MapLeft(RefusalExtensions.ToException)
                .Map(_ => order))
            .BindAsync(order => SaveAsync(order, cancellationToken));

    private async Task<Either<Exception, ApprovedRefund>> SaveAsync(RefundOrder order, CancellationToken cancellationToken)
    {
        audit.Record(new AuditEvent("refund.approved", Target: $"order:{order.Id}"));
        await db.SaveChangesAsync(cancellationToken);

        return await domainEvents.DispatchAsync(order, cancellationToken)
            .MapAsync(_ => new ApprovedRefund(db.VersionOf(order)));
    }
}
