using NEvo.Authorization;
using NEvo.Iam;

namespace NEvo.IamPoc.Host;

/// <summary>PoC only: the permissions and roles of an imaginary invoicing application, so the console has something real to assign.</summary>
internal static class ExampleApplication
{
    private static readonly ScopeDimension<string> Company = new("company");

    private static PermissionDescriptor Define(string id, string name)
        => Permission.Define(id, name).InGroup("Faktury").ScopedBy(Company);

    public sealed class ReadInvoices : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Define("invoices.read", "Przeglądanie faktur");
    }

    public sealed class EditInvoices : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Define("invoices.edit", "Wystawianie i poprawianie faktur");
    }

    public sealed class ApproveInvoices : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Define("invoices.approve", "Akceptacja faktur");
    }

    public sealed class ExportReports : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Define("reports.export", "Eksport raportów");
    }

    public static IamBuilder AddExampleRoles(this IamBuilder iam) => iam
        .AddRoleTemplate("sales", "Sprzedaż", role => role.Grants<ReadInvoices>())
        .AddRoleTemplate("accounting", "Księgowość", role => role.Grants<ReadInvoices>().Grants<EditInvoices>())
        .AddRoleTemplate("invoice-approval", "Akceptacja faktur", role => role.Grants<ReadInvoices>().Grants<ApproveInvoices>())
        .AddRoleTemplate("management", "Zarząd", role => role.Grants<ReadInvoices>().Grants<ApproveInvoices>().Grants<ExportReports>());
}
