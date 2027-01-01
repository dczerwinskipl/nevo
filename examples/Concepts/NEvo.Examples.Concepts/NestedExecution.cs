using LanguageExt;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using Shop.Invoicing.Persistence;
using Shop.Invoicing.UseCases;
using static LanguageExt.Prelude;

namespace Shop;

// Nested Messaging and direct transactional execution: one transaction, in either direction.
public sealed record IssueInvoice(Guid CompanyId, string Number, decimal Amount) : Command;
public sealed record InvoiceIssued(Guid InvoiceId) : Event;

public sealed class IssueInvoiceHandler(InvoiceService invoices, IEventPublisher events) : ICommandHandler<IssueInvoice>
{
    // Direction 1: a direct call inside a handler joins the message transaction.
    public Task<Either<Exception, Unit>> HandleAsync(IssueInvoice command, IMessageContext context, CancellationToken ct) =>
        invoices.CreateAsync(command.CompanyId, command.Number, command.Amount, ct)
            .BindAsync(id => events.PublishAsync(new InvoiceIssued(id), ct));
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

public sealed record RecordPayment(Guid InvoiceId, decimal Amount) : Command;

[Transactional(TransactionPropagation.RequiresNew, Retry = TransactionRetryMode.Enabled)]   // explicit override, same policy model
public sealed class RecordPaymentHandler(ShopDbContext db) : ICommandHandler<RecordPayment>
{
    public async Task<Either<Exception, Unit>> HandleAsync(RecordPayment command, IMessageContext context, CancellationToken ct)
    {
        var invoice = await db.Invoices.FindAsync([command.InvoiceId], ct);
        if (invoice is null)
        {
            return new InvoiceNotFoundException(command.InvoiceId);
        }

        return invoice.RecordPayment(command.Amount).MapLeft(RefusalExtensions.ToException);
    }
}
