using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.ExampleApp.ServiceA.Api.Invoicing;

[RequirePermission<ReadInvoices>]                                      // no grant at all -> 403; otherwise rows are filtered
public sealed record GetInvoices(int Skip = 0, int Take = 20) : Query<InvoicePage>;

public sealed class GetInvoicesHandler(IAuthorizer authorizer, Database.ExampleDbContext db) : IQueryHandler<GetInvoices, InvoicePage>
{
    public Task<Either<Exception, InvoicePage>> HandleAsync(GetInvoices query, IMessageContext context, CancellationToken ct)
    {
        var visible = authorizer.For<ReadInvoices>().Query(db.Invoices);   // recipe: no I/O, no IQueryable exposed

        return visible
            .OrderBy(i => i.Number)
            .Skip(query.Skip).Take(query.Take)                         // paging applies after the authorization filter
            .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
            .ToListAsync(ct)
            .BindAsync(items => visible.CountAsync(ct)                 // the total counts the same authorized rows
                .MapAsync(total => new InvoicePage(items, total)));
    }
}

[RequirePermission<ReadInvoices>]
public sealed record GetInvoice(Guid InvoiceId) : Query<InvoiceDto>;

public sealed class GetInvoiceHandler(IAuthorizer authorizer, Database.ExampleDbContext db) : IQueryHandler<GetInvoice, InvoiceDto>
{
    // Right(dto)                     -> 200
    // Left(InvoiceNotFoundException) -> 404: absent OR not visible to this caller (no existence leak)
    // Left(PermissionDenied / IdentityUnavailable) -> 403
    public Task<Either<Exception, InvoiceDto>> HandleAsync(GetInvoice query, IMessageContext context, CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .AsNoTracking()
            .Where(i => i.Id == query.InvoiceId)
            .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
            .SingleOrNoneAsync(ct)
            .RequireSome(() => new InvoiceNotFoundException(query.InvoiceId));
}
