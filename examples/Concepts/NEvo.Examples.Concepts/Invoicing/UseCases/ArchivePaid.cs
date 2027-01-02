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

[RequirePermission<UpdateInvoices>]
public sealed record ArchivePaid : Command;

public sealed class ArchivePaidHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<ArchivePaid>
{
    public Task<Either<Exception, Unit>> HandleAsync(ArchivePaid command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<UpdateInvoices>().Query(db.Invoices)
            .Where(i => i.Status == InvoiceStatus.Paid)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvoiceStatus.Archived), ct)   // never a scope-bearing member
            .MapAsync(_ => unit);
}
