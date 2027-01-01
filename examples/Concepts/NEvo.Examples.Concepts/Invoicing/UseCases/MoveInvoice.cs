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
public sealed record MoveInvoice(Guid InvoiceId, Guid NewCompanyId) : Command;

public sealed class MoveInvoiceHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<MoveInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(MoveInvoice command, IMessageContext context, CancellationToken ct)
    {
        var update = authorizer.For<UpdateInvoices>();
        return update.Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .BindAsync(invoice => update.EnsureAsync(new InvoiceTarget(command.NewCompanyId), ct)   // destination: 403 if not granted
                .MapAsync(_ => { invoice.ChangeCompany(command.NewCompanyId); return unit; }));
    }
}
