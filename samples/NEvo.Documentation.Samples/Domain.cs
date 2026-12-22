using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;

namespace Shop.Invoicing;

// ===================================================================================================================
// 0. Domain, permissions and bindings (the pieces §5 needs; the full §0 arrives with the authorization consumer API)
// ===================================================================================================================
public enum InvoiceStatus { Draft, Issued, Paid, Archived }

public sealed class Invoice
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Number { get; private set; } = "";
    public Guid CompanyId { get; private set; }
    public decimal Amount { get; private set; }
    public InvoiceStatus Status { get; private set; }
    public List<InvoiceLine> Lines { get; } = [];

    public static Invoice Create(Guid companyId, string number, decimal amount) =>
        new() { CompanyId = companyId, Number = number, Amount = amount };
    public void ChangeAmount(decimal amount) => Amount = amount;
    public void ChangeCompany(Guid companyId) => CompanyId = companyId;
}
public sealed class InvoiceLine { public Guid Id { get; set; } public string Product { get; set; } = ""; public decimal Amount { get; set; } }

public sealed class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options)
{
    public DbSet<Invoice> Invoices => Set<Invoice>();
}

public static class InvoiceScopes { public static readonly ScopeDimension<Guid> Company = new("company"); }

public sealed class CreateInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.create", "Create invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }

public sealed record InvoiceTarget(Guid CompanyId);           // a destination checked with EnsureAsync

public sealed class InvoiceBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder b)
    {
        b.For<Invoice>().Dimension(InvoiceScopes.Company, i => i.CompanyId);
        b.For<InvoiceTarget>().Dimension(InvoiceScopes.Company, t => t.CompanyId);
    }
}
