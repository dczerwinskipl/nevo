using NEvo.Authorization;

namespace NEvo.IamConsole.Host.Authorization;

// The permissions of an imaginary invoicing application, so the console has something real to assign.
internal static class ExamplePermissions
{
    public static PermissionDescriptor Define(string id, string name)
        => Permission.Define(id, name).InGroup("Faktury").ScopedBy(ExampleScopes.Company);
}

public sealed class ReadInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = ExamplePermissions.Define("invoices.read", "Przeglądanie faktur");
}

public sealed class EditInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = ExamplePermissions.Define("invoices.edit", "Wystawianie i poprawianie faktur");
}

public sealed class ApproveInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = ExamplePermissions.Define("invoices.approve", "Akceptacja faktur");
}

public sealed class ExportReports : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = ExamplePermissions.Define("reports.export", "Eksport raportów");
}
