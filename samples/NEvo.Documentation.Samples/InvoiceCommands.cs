using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using static LanguageExt.Prelude;

namespace Shop.Invoicing;

// ===================================================================================================================
// 4. Create, update, delete
// ===================================================================================================================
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
