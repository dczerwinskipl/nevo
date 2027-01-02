using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Domain;
using Shop.Invoicing.Persistence;
using static LanguageExt.Prelude;

namespace Shop.Invoicing.UseCases;

[RequirePermission<UpdateInvoices>]
public sealed record ChangeInvoiceAmount(Guid InvoiceId, decimal Amount) : Command;

public sealed class ChangeInvoiceAmountHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<ChangeInvoiceAmount>
{
    public Task<Either<Exception, Unit>> HandleAsync(ChangeInvoiceAmount command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<UpdateInvoices>().Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)                                     // tracked entity, loaded through the update permission
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .MapAsync(invoice => { invoice.ChangeAmount(command.Amount); return unit; });
}
