using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Core;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Domain;
using Shop.Invoicing.Persistence;

namespace Shop.Invoicing.UseCases;

public sealed record CompanyTotal(Guid CompanyId, decimal Total);

public sealed class InvoiceStatistics(IAuthorizer authorizer, ShopDbContext db)
{
    public Task<Either<Exception, IReadOnlyList<CompanyTotal>>> TotalsByCompanyAsync(CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .GroupBy(i => i.CompanyId)
            .Select(g => new CompanyTotal(g.Key, g.Sum(i => i.Amount)))
            .ToListAsync(ct);                                          // one GROUP BY over authorized rows only

    public Task<Either<Exception, decimal>> OpenAmountAsync(CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .Where(i => i.Status == InvoiceStatus.Issued)
            .SumAsync(i => i.Amount, ct);                              // 0 when nothing is visible

    public Task<Either<Exception, Option<decimal>>> LargestInvoiceAsync(CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .MaxAsync(i => i.Amount, ct);                              // None when nothing is visible (value type, still distinguishable)
}
