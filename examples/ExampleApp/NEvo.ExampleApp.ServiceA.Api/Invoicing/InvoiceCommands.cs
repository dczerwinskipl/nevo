using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using static LanguageExt.Prelude;

namespace NEvo.ExampleApp.ServiceA.Api.Invoicing;

[RequirePermission<CreateInvoices>]                                    // scope checked on the message (binding of CreateInvoice)
public sealed record CreateInvoice(Guid CompanyId, string Number, decimal Amount) : Command;

public sealed class CreateInvoiceHandler(Database.ExampleDbContext db) : ICommandHandler<CreateInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(CreateInvoice command, IMessageContext context, CancellationToken ct)
    {
        db.Invoices.Add(Invoice.Create(command.CompanyId, command.Number, command.Amount));
        return UnitExt.DefaultEitherTask;                              // commands are Required: flushed and committed on Right
    }
}

[RequirePermission<UpdateInvoices>]
public sealed record ChangeInvoiceAmount(Guid InvoiceId, decimal Amount) : Command;

public sealed class ChangeInvoiceAmountHandler(IAuthorizer authorizer, Database.ExampleDbContext db) : ICommandHandler<ChangeInvoiceAmount>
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

public sealed class MoveInvoiceHandler(IAuthorizer authorizer, Database.ExampleDbContext db) : ICommandHandler<MoveInvoice>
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

[RequirePermission<ApproveInvoices>]
public sealed record ApproveInvoice(Guid InvoiceId) : Command;

public sealed class ApproveInvoiceHandler(IAuthorizer authorizer, Database.ExampleDbContext db) : ICommandHandler<ApproveInvoice>
{
    // The approval limit is a kind-2 condition of the Invoice binding: an invoice above it is simply not loaded (404).
    public Task<Either<Exception, Unit>> HandleAsync(ApproveInvoice command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<ApproveInvoices>().Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .MapAsync(invoice => { invoice.Approve(); return unit; });
}

[RequirePermission<DeleteInvoices>]
public sealed record DeleteInvoice(Guid InvoiceId) : Command;

public sealed class DeleteInvoiceHandler(IAuthorizer authorizer, Database.ExampleDbContext db) : ICommandHandler<DeleteInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(DeleteInvoice command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<DeleteInvoices>().Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .MapAsync(invoice => { db.Invoices.Remove(invoice); return unit; });
}
