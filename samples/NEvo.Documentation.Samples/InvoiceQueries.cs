using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace Shop.Invoicing;

// ===================================================================================================================
// 2. Scoped collection reads: filtering, pagination, aggregation
// ===================================================================================================================
[RequirePermission<ReadInvoices>]                                      // no grant at all -> 403; otherwise rows are filtered
public sealed record GetInvoices(int Skip, int Take) : Query<InvoicePage>;

public sealed class GetInvoicesHandler(IAuthorizer authorizer, ShopDbContext db) : IQueryHandler<GetInvoices, InvoicePage>
{
    public Task<Either<Exception, InvoicePage>> HandleAsync(GetInvoices query, IMessageContext context, CancellationToken ct)
    {
        var issued = authorizer.For<ReadInvoices>()
            .Query(db.Invoices)                                        // recipe: no I/O, no IQueryable exposed
            .Where(i => i.Status != InvoiceStatus.Draft);

        return issued
            .OrderBy(i => i.Number)
            .Skip(query.Skip).Take(query.Take)
            .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
            .ToListAsync(ct)                                           // WHERE(P) AND Status <> Draft ORDER BY .. OFFSET .. LIMIT
            .BindAsync(items => issued.CountAsync(ct)                  // COUNT over the same authorized filter
                .MapAsync(total => new InvoicePage(items, total)));
    }
}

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

// ===================================================================================================================
// 3. Reading a single resource
// ===================================================================================================================
[RequirePermission<ReadInvoices>]
public sealed record GetInvoice(Guid InvoiceId) : Query<InvoiceDto>;

public sealed class GetInvoiceHandler(IAuthorizer authorizer, ShopDbContext db) : IQueryHandler<GetInvoice, InvoiceDto>
{
    // Right(dto)                      -> 200
    // Left(InvoiceNotFoundException)  -> 404: absent OR not visible to this caller (no existence leak)
    // Left(PermissionDenied / IdentityUnavailable) -> 403;  Left(AccessResolution / database error) -> 500
    public Task<Either<Exception, InvoiceDto>> HandleAsync(GetInvoice query, IMessageContext context, CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .AsNoTracking()
            .Where(i => i.Id == query.InvoiceId)
            .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
            .SingleOrNoneAsync(ct)                                     // Either<Exception, Option<InvoiceDto>>
            .RequireSome(() => new InvoiceNotFoundException(query.InvoiceId));
}
