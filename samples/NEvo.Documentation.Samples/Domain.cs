using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Messaging.Context;

namespace Shop.Invoicing;

// ===================================================================================================================
// 0. Domain, permissions and bindings (shared by every example)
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

public sealed class ReadInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.read", "Read invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }
public sealed class CreateInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.create", "Create invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }
public sealed class UpdateInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.update", "Update invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }
public sealed class DeleteInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.delete", "Delete invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }
public sealed class ExportReports : IPermissionDefinition   // unscoped
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("reports.export", "Export reports"); }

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

public sealed class InvoiceNotFoundException(Guid id) : ResourceNotFoundException($"Invoice {id} not found.");

public sealed record InvoiceDto(Guid Id, string Number, decimal Amount);
public sealed record InvoicePage(IReadOnlyList<InvoiceDto> Items, int Total);
public sealed record CompanyTotal(Guid CompanyId, decimal Total);
