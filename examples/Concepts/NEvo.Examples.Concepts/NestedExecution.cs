using LanguageExt;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace Shop.Invoicing;

// ===================================================================================================================
// 6. Nested Messaging and direct transactional execution (one transaction, either direction)
// ===================================================================================================================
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
        transactions.ExecuteAsync(token =>
            lines.Fold(UnitExt.DefaultEitherTask, (previous, line) =>
                previous.BindAsync(_ => commands.DispatchAsync(new CreateInvoice(line.CompanyId, line.Number, line.Amount), token))), ct);
}

[Transactional(TransactionPropagation.RequiresNew, Retry = TransactionRetryMode.Enabled)]   // explicit override, same policy model
public sealed class RecordPaymentHandler(ShopDbContext db) : ICommandHandler<RecordPayment>
{
    public Task<Either<Exception, Unit>> HandleAsync(RecordPayment command, IMessageContext context, CancellationToken ct)
    {
        db.Invoices.Local.FirstOrDefault(i => i.Id == command.InvoiceId)?.ChangeAmount(0m);   // placeholder
        return UnitExt.DefaultEitherTask;
    }
}
public sealed record RecordPayment(Guid InvoiceId, decimal Amount) : Command;
