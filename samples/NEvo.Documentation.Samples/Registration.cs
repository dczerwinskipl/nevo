using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Transactions;

namespace Shop.Invoicing;

// ===================================================================================================================
// 7. Registration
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

    // Interim registration of this slice: Common plus local roles with the authorization API that exists today. The full
    // LocalRoles and EmbeddedIam registrations of §7 (HTTP identity, message authorization, embedded IAM) replace it later.
    public static void LocalRoles(WebApplicationBuilder builder)
    {
        Common(builder);
        builder.Services.AddNevoAuthorization(auth => auth
            .AddPermissionsFrom(typeof(CreateInvoices).Assembly)
            .AddScopeBindings<InvoiceBindings>()
            .UseLocalRoles(roles =>
            {
                roles.Role("accountant").Grants<CreateInvoices>();
                roles.AssignFromClaim("role");                                 // unscoped roles from the token
                roles.Assign(new Principal(PrincipalKind.User, "anna"), "accountant", a => a
                    .Scope(InvoiceScopes.Company, CompanyA, CompanyB));
            }));
    }
}
