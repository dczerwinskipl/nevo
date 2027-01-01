using NEvo.Iam;
using NEvo.IamConsole.Host.Authorization;

namespace NEvo.IamConsole.Host;

/// <summary>The roles of the imaginary invoicing application, made of its permissions in <c>Authorization/</c>.</summary>
internal static class ExampleApplication
{
    public static IamBuilder AddExampleRoles(this IamBuilder iam) => iam
        .AddRoleTemplate("sales", "Sprzedaż", role => role.Grants<ReadInvoices>())
        .AddRoleTemplate("accounting", "Księgowość", role => role.Grants<ReadInvoices>().Grants<EditInvoices>())
        .AddRoleTemplate("invoice-approval", "Akceptacja faktur", role => role.Grants<ReadInvoices>().Grants<ApproveInvoices>())
        .AddRoleTemplate("management", "Zarząd", role => role.Grants<ReadInvoices>().Grants<ApproveInvoices>().Grants<ExportReports>());
}
