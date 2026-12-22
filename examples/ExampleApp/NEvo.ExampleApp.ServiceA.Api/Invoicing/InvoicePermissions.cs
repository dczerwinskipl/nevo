using NEvo.Authorization;

namespace NEvo.ExampleApp.ServiceA.Api.Invoicing;

public static class InvoiceScopes
{
    public static readonly ScopeDimension<Guid> Company = new("company");
}

public sealed class ReadInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("invoices.read", "Read invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

public sealed class CreateInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("invoices.create", "Create invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

public sealed class UpdateInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("invoices.update", "Update invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

public sealed class ApproveInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("invoices.approve", "Approve invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

public sealed class DeleteInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("invoices.delete", "Delete invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

/// <summary>A destination company, checked with <c>EnsureAsync</c> when an invoice moves.</summary>
public sealed record InvoiceTarget(Guid CompanyId);

public sealed class InvoiceBindings : IScopeBindingProvider
{
    /// <summary>Invoices above this amount cannot be approved by anyone holding only the plain permission.</summary>
    public const decimal ApprovalLimit = 10_000m;

    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<Invoice>()
            .Dimension(InvoiceScopes.Company, i => i.CompanyId)
            .Condition<ApproveInvoices>((i, _) => i.Amount <= ApprovalLimit);   // kind 2: part of the query and of point checks
        bindings.For<InvoiceTarget>().Dimension(InvoiceScopes.Company, t => t.CompanyId);
        bindings.For<CreateInvoice>().Dimension(InvoiceScopes.Company, c => c.CompanyId);   // checked on the message
    }
}
