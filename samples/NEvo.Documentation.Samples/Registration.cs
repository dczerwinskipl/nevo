using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Transactions;

namespace Shop.Invoicing;

// ===================================================================================================================
// 7. Registration: local roles (levels 1-2) versus embedded IAM (level 3) — application code above is identical
// ===================================================================================================================
public static class Registration
{
    static readonly Guid CompanyA = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    static readonly Guid CompanyB = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    public static void Common(WebApplicationBuilder builder)
    {
        builder.Services.AddDbContext<ShopDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Shop")));
        builder.Services.AddEntityFrameworkTransactions<ShopDbContext>();     // coordinator + provider + ITransactionalExecutor
        builder.Services.AddTransactionalExecution(o =>                        // optional; defaults shared by both paths
            o.DefaultRetryMode = TransactionRetryMode.Enabled);               // safe: applies to re-executable units only
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddQueries();
        builder.Services.AddEvents();
        builder.Services.AddTransactionalMessaging();                         // same engine, same defaults
    }

    public static void LocalRoles(WebApplicationBuilder builder)
    {
        Common(builder);
        builder.Services.AddNevoAuthorization(auth => auth
            .AddPermissionsFrom(typeof(ReadInvoices).Assembly)
            .AddScopeBindings<InvoiceBindings>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("accountant").Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>();
                roles.Role("reporter").Grants<ExportReports>();
                roles.AssignFromClaim("role");                                 // unscoped roles from the token
                roles.Assign(new Principal(PrincipalKind.User, "anna"), "accountant", a => a
                    .Scope(InvoiceScopes.Company, CompanyA, CompanyB)
                    .Restrict<UpdateInvoices, Guid>(InvoiceScopes.Company, CompanyA));
            }));
    }

    public static void EmbeddedIam(WebApplicationBuilder builder)
    {
        Common(builder);
        builder.Services.AddNevoAuthorization(auth => auth
            .AddPermissionsFrom(typeof(ReadInvoices).Assembly)
            .AddScopeBindings<InvoiceBindings>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseNevoIam());                                                    // the only line that differs in AddNevoAuthorization
        builder.Services.AddNevoIam(builder.Configuration, iam => iam
            .UseDbContext(o => o.UseSqlite(builder.Configuration.GetConnectionString("Iam")))
            .AddRoleTemplate("accountant", "Accountant", r => r.Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>()));
    }

    public static void Endpoints(WebApplication app)
    {
        app.MapGet("/reports/export", (ReportService reports, CancellationToken ct) => reports.ExportAsync(ct))
           .RequirePermission<ExportReports>();                                // HTTP edge check, complements message checks
        app.MapNevoIam();                                                      // embedded IAM only
    }
}
