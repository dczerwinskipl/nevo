using NEvo.Authorization;
using Shop.Invoicing.Domain;
using Shop.Invoicing.UseCases;

namespace Shop.Invoicing.Authorization;

public sealed record InvoiceTarget(Guid CompanyId);           // a destination checked with EnsureAsync

public sealed class InvoiceBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder b)
    {
        b.For<Invoice>().Dimension(InvoiceScopes.Company, i => i.CompanyId);
        b.For<InvoiceTarget>().Dimension(InvoiceScopes.Company, t => t.CompanyId);
        b.For<CreateInvoice>().Dimension(InvoiceScopes.Company, c => c.CompanyId);   // checked on the message, before the handler
    }
}
