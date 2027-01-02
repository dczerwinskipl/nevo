using LanguageExt;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Ddd;
using NEvo.Transactions;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Domain;
using Shop.Invoicing.Persistence;
using Shop.Invoicing.UseCases;

namespace Shop;

// Direct transactional execution, without Messaging.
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

// A unit that needs a transaction of its own: the audit log comes from the scope the engine opened for it.
public sealed class LoginAuditService(IAuditedExecutor audited)
{
    public Task<Either<Exception, Unit>> RecordFailedLoginAsync(string userName, CancellationToken ct) =>
        audited.ExecuteAsync<IAuditLog, Unit>("login.failed", TransactionPolicy.RequiresNew,   // survives the caller's rollback
            (audit, _) =>
            {
                audit.Record(new AuditEvent("login.failed", Target: userName) { Outcome = AuditOutcome.Denied });
                return UnitExt.DefaultEitherTask;
            }, ct);
}

public sealed class DraftIssuer(ShopDbContext db)
{
    public async Task<Either<Exception, Unit>> IssueAsync(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await db.Invoices.FindAsync([invoiceId], ct);
        if (invoice is null)
        {
            return new InvoiceNotFoundException(invoiceId);
        }

        return invoice.Issue().MapLeft(RefusalExtensions.ToException);
    }
}

public sealed class IssueDraftJob(ITransactionalExecutor transactions)
{
    // Retried on transient failures when retry is enabled (globally or here); each attempt gets a fresh scope and DraftIssuer.
    public Task<Either<Exception, Unit>> RunAsync(Guid invoiceId, CancellationToken ct) =>
        transactions.ExecuteAsync<DraftIssuer, Unit>((issuer, token) => issuer.IssueAsync(invoiceId, token), ct);
}
