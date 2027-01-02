using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Domain;
using Shop.Invoicing.Persistence;

namespace Shop.Invoicing.UseCases;

[RequirePermission<CreateInvoices>]                                    // scope checked on the message (binding of CreateInvoice)
public sealed record CreateInvoice(Guid CompanyId, string Number, decimal Amount) : Command;

public sealed class CreateInvoiceHandler(ShopDbContext db) : ICommandHandler<CreateInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(CreateInvoice command, IMessageContext context, CancellationToken ct)
    {
        db.Invoices.Add(Invoice.Create(command.CompanyId, command.Number, command.Amount));
        return UnitExt.DefaultEitherTask;                              // commands are Required: flushed and committed on Right
    }
}
