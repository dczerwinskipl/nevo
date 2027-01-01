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
