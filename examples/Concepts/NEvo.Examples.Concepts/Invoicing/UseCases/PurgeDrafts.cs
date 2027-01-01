using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Domain;
using Shop.Invoicing.Persistence;
using static LanguageExt.Prelude;

namespace Shop.Invoicing.UseCases;

[RequirePermission<DeleteInvoices>]
public sealed record PurgeDrafts : Command;

public sealed class PurgeDraftsHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<PurgeDrafts>
{
    public Task<Either<Exception, Unit>> HandleAsync(PurgeDrafts command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<DeleteInvoices>().Query(db.Invoices)
            .Where(i => i.Status == InvoiceStatus.Draft)
            .ExecuteDeleteAsync(ct)                                    // one DELETE ... WHERE P AND Status = Draft
            .MapAsync(_ => unit);
}
