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

[RequirePermission<DeleteInvoices>]
public sealed record DeleteInvoice(Guid InvoiceId) : Command;

public sealed class DeleteInvoiceHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<DeleteInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(DeleteInvoice command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<DeleteInvoices>().Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .MapAsync(invoice => { db.Invoices.Remove(invoice); return unit; });
}
