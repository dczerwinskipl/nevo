using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Transactions;

namespace Shop.Invoicing;

// ===================================================================================================================
// 5. Direct transactional execution (no Messaging involved)
// ===================================================================================================================
public sealed class InvoiceService(ITransactionalExecutor transactions, IAuthorizer authorizer, ShopDbContext db)
{
    // The common case: a block in the caller's scope. Joins an active transaction or opens one; Right commits, Left rolls back.
    public Task<Either<Exception, Guid>> CreateAsync(Guid companyId, string number, decimal amount, CancellationToken ct) =>
        transactions.ExecuteAsync(token =>
            authorizer.For<CreateInvoices>().EnsureAsync(new InvoiceTarget(companyId), token)
                .MapAsync(_ =>
                {
                    var invoice = Invoice.Create(companyId, number, amount);
                    db.Invoices.Add(invoice);
                    return invoice.Id;
                }), ct);
}

// A unit that may need its own transaction or retries: dependencies come from the scope the engine chose.
public interface IAuditLog { Task<Either<Exception, Unit>> AppendAsync(string entry, CancellationToken ct); }

public sealed class LoginAuditService(ITransactionalExecutor transactions)
{
    public Task<Either<Exception, Unit>> RecordFailedLoginAsync(string userName, CancellationToken ct) =>
        transactions.ExecuteAsync<IAuditLog, Unit>(TransactionPolicy.RequiresNew,       // survives the caller's rollback
            (audit, token) => audit.AppendAsync($"failed login: {userName}", token), ct);
}

public sealed class StockReservation(ShopDbContext db)
{
    public Task<Either<Exception, Unit>> ReserveAsync(Guid invoiceId, CancellationToken ct)
    {
        db.Invoices.Local.FirstOrDefault(i => i.Id == invoiceId);   // placeholder for real reservation work on this scope's context
        return UnitExt.DefaultEitherTask;
    }
}

public sealed class ReservationJob(ITransactionalExecutor transactions)
{
    // Retried on transient failures when retry is enabled (globally or here); each attempt gets a fresh scope and StockReservation.
    public Task<Either<Exception, Unit>> RunAsync(Guid invoiceId, CancellationToken ct) =>
        transactions.ExecuteAsync<StockReservation, Unit>(
            (reservation, token) => reservation.ReserveAsync(invoiceId, token), ct);
}
