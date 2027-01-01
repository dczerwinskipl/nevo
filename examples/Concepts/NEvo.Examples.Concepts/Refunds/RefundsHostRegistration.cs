using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Transactions;
using Shop.Accounts;

namespace Shop.Refunds;

/// <summary>
/// Complete host composition for the Refunds and Accounts modules: persistence, shared transactions,
/// repeatable operations, authorization, audit, and HTTP endpoint mapping.
/// </summary>
public static class RefundsHostRegistration
{
    public static void Configure(
        WebApplicationBuilder builder,
        Action<DbContextOptionsBuilder> configureDb,
        Action<NevoAuthorizationBuilder> configureAccess)
    {
        builder.Services.AddDbContext<RefundsDbContext>(configureDb);
        builder.Services.AddEntityFrameworkTransactions<RefundsDbContext>("refunds");
        builder.Services.AddTransactionalExecution(o => o.DefaultStoreKey = "refunds");
        builder.Services.AddTransactionalMessaging(o =>
        {
            o.DefaultRetryMode = TransactionRetryMode.Enabled;
            o.Retry.RetryOnConcurrencyConflict = true;
        });

        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddEvents();
        builder.Services.AddOperations(o => o.Retention = TimeSpan.FromDays(7));
        builder.Services.AddEntityFrameworkOperations<RefundsDbContext>();
        builder.Services.AddRefunds();
        builder.Services.AddAccounts();

        builder.Services.AddNevoAuthorization(auth =>
        {
            auth.AddPermission<ApproveRefunds>()
                .AddScopeBindings<RefundBindings>()
                .AddEntityFrameworkQueries()
                .AddHttpIdentity()
                .AddMessageAuthorization();

            configureAccess(auth);
        });

        builder.Services.AddNevoAudit(audit => audit
            .AddEntityFrameworkLog<RefundsDbContext>()
            .AddMessageAudit());
    }

    public static void Map(WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapRefunds();
    }
}
