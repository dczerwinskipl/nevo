using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Persistence;
using Shop.Invoicing.UseCases;
using static LanguageExt.Prelude;

namespace Shop;

// Nested Messaging and direct transactional execution: one transaction, in either direction.
public sealed record IssueInvoice(Guid CompanyId, string Number, decimal Amount) : Command;
public sealed record InvoiceIssued(Guid InvoiceId) : Event;

public sealed class IssueInvoiceHandler(InvoiceService invoices, DraftIssuer issuer, IEventPublisher events)
    : ICommandHandler<IssueInvoice>
{
    // Direction 1: a direct call inside a handler joins the message transaction.
    // The handler publishes the event itself, because Invoice raises no domain events and this file is about transactions;
    // Refunds shows a domain event that becomes an integration event.
    public Task<Either<Exception, Unit>> HandleAsync(IssueInvoice command, IMessageContext context, CancellationToken ct) =>
        invoices.CreateAsync(command.CompanyId, command.Number, command.Amount, ct)
            .BindAsync(id => issuer.IssueAsync(id, ct)
                .BindAsync(_ => events.PublishAsync(new InvoiceIssued(id), ct)));
}

public sealed record InvoiceImportLine(Guid CompanyId, string Number, decimal Amount);

public sealed class InvoiceImport(ITransactionalExecutor transactions, ICommandDispatcher commands)
{
    // Direction 2: commands dispatched inside direct execution join its transaction; any Left rolls back the whole import.
    public Task<Either<Exception, Unit>> ImportAsync(IReadOnlyList<InvoiceImportLine> lines, CancellationToken ct) =>
        transactions.ExecuteAsync<Unit>(async token =>
        {
            foreach (var line in lines)
            {
                var created = await commands.DispatchAsync(new CreateInvoice(line.CompanyId, line.Number, line.Amount), token);
                if (created.IsLeft)
                {
                    return created;
                }
            }

            return unit;
        }, ct);
}

[RequirePermission<UpdateInvoices>]
public sealed record RecordPayment(Guid InvoiceId, decimal Amount) : Command;

[Transactional(TransactionPropagation.RequiresNew, Retry = TransactionRetryMode.Enabled)]   // explicit override, same policy model
public sealed class RecordPaymentHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<RecordPayment>
{
    public Task<Either<Exception, Unit>> HandleAsync(RecordPayment command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<UpdateInvoices>().Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .BindAsync(invoice => invoice.RecordPayment(command.Amount).MapLeft(RefusalExtensions.ToException));
}
