using System.Data.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Transactions;
using Shop.Accounts;
using Shop.Accounts.Persistence;
using Shop.Refunds;
using Shop.Refunds.Authorization;
using Shop.Refunds.Persistence;

namespace Shop.Hosts;

/// <summary>
/// Complete composition of a host for the Refunds and Accounts modules: one connection and one transaction for both
/// DbContexts, repeatable operations, authorization, audit and the endpoints.
/// </summary>
public static class RefundsHost
{
    private const string Store = "refunds";

    public static void Configure(
        WebApplicationBuilder builder,
        Func<IServiceProvider, DbConnection> connect,
        Action<DbContextOptionsBuilder, DbConnection> useDatabase,
        Action<NevoAuthorizationBuilder> configureAccess)
    {
        // Each module has a DbContext of its own. Sharing the connection is what lets them commit together.
        builder.Services.AddEntityFrameworkSharedConnection(connect, Store);
        builder.Services.AddTransactionalDbContext<RefundsDbContext>(
            (_, connection, options) => useDatabase(options, connection), Store);
        builder.Services.AddTransactionalDbContext<AccountsDbContext>(
            (_, connection, options) => useDatabase(options, connection), Store);
        builder.Services.AddTransactionalExecution(o => o.DefaultStoreKey = Store);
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
