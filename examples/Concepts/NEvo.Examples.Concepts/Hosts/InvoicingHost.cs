using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Transactions;
using Shop.Invoicing;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Persistence;

namespace Shop.Hosts;

/// <summary>A host of Invoicing: local roles or embedded IAM. The code of the module is the same in both.</summary>
public static class InvoicingHost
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
        builder.Services.AddInvoicing();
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

    /// <param name="builder">The builder of the host.</param>
    /// <param name="configureIamDatabase">What the caller adds to the options of the IAM database; only NEvo.Iam may configure its context.</param>
    public static void EmbeddedIam(WebApplicationBuilder builder, Action<DbContextOptionsBuilder>? configureIamDatabase = null)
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
            .UseDbContext(o =>
            {
                o.UseSqlite(builder.Configuration.GetConnectionString("Iam"));
                configureIamDatabase?.Invoke(o);
            })
            .AddRoleTemplate("accountant", "Accountant", r => r.Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>()));
    }

    public static void Endpoints(WebApplication app)
    {
        app.MapInvoicing();
        app.MapNevoIam();                                                      // embedded IAM only
    }
}
