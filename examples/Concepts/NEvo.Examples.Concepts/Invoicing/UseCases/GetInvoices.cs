using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Domain;
using Shop.Invoicing.Persistence;

namespace Shop.Invoicing.UseCases;

public sealed record InvoicePage(IReadOnlyList<InvoiceDto> Items, int Total);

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
