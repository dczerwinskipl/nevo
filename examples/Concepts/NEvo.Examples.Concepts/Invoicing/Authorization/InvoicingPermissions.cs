using NEvo.Authorization;

namespace Shop.Invoicing.Authorization;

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
