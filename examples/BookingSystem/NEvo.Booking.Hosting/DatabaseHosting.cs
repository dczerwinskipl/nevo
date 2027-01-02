using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NEvo.Audit.EntityFramework;
using NEvo.Audit.Internal;
using NEvo.Booking.Hosting;
using NEvo.Messaging.Operations;
using NEvo.Transactions;

namespace Microsoft.Extensions.DependencyInjection;

public static class BookingDatabaseHosting
{
    /// <summary>The shared connection of the host, as its named and default transaction store.</summary>
    public static IServiceCollection AddBookingDatabase(this IServiceCollection services)
    {
        services.TryAddSingleton<BookingDatabase>();
        services.AddEntityFrameworkSharedConnection(
            sp => sp.GetRequiredService<BookingDatabase>().CreateConnection(), BookingDatabase.StoreKey);
        services.AddTransactionalExecution(o =>
        {
            o.DefaultStoreKey = BookingDatabase.StoreKey;
            o.DefaultRetryMode = TransactionRetryMode.Enabled;
            o.Retry.RetryOnConcurrencyConflict = true;
        });
        services.AddEntityFrameworkTransactions(b => b.TreatAsTransient(IsTransient));
        return services;
    }

    /// <summary>
    /// The errors of SQL Server after which the same message may be sent again: a deadlock (1205), a database that is not
    /// available (4060), a time limit (-2) and a lost connection (class 20 and above). SqlClient itself calls none of them
    /// transient, so without this an event is counted as failed and set aside after some attempts.
    /// </summary>
    private static bool IsTransient(DbException error)
        => error is SqlException { Number: 1205 or 4060 or -2 } or SqlException { Class: >= 20 };

    /// <summary>A context on the shared connection; its migrations run before the host starts, in the order of these calls.</summary>
    public static IServiceCollection AddBookingDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : DbContext
    {
        services.AddTransactionalDbContext<TContext>(
            (sp, connection, options) => sp.GetRequiredService<BookingDatabase>().Configure(options, connection, schema),
            BookingDatabase.StoreKey);
        services.AddSingleton(new MigratedContext(typeof(TContext)));
        return services;
    }

    /// <summary>
    /// The one audit log of the host, for the handlers marked <c>[Audited]</c>. Call it after the contexts of the modules are
    /// registered, and name those to track.
    /// </summary>
    public static IServiceCollection AddBookingAudit(
        this IServiceCollection services, string application, Action<EntityFrameworkAuditLogBuilder<AuditDbContext>> track)
    {
        services.AddBookingDbContext<AuditDbContext>(AuditDbContext.Schema);
        services.AddNevoAudit(audit => audit
            .Configure(o => o.ApplicationContext = application)
            .AddEntityFrameworkLog<AuditDbContext>(track)
            .AddMessageAudit());
        services.AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name);
        return services;
    }

    /// <summary>
    /// The one operations store of the host, for repeatable user commands (<see cref="IRepeatableMessage"/>).
    /// </summary>
    public static IServiceCollection AddBookingOperations(
        this IServiceCollection services, Action<OperationOptions>? configure = null)
    {
        services.AddBookingDbContext<OperationsDbContext>(OperationsDbContext.Schema);
        services.AddOperations(configure);
        services.AddEntityFrameworkOperations<OperationsDbContext>();
        return services;
    }

    /// <summary>
    /// Runs all migrations one after another, before the host starts: several contexts of one database must not create it at the same
    /// time, and nothing may run on tables that are not there yet.
    /// </summary>
    public static async Task MigrateBookingDatabaseAsync(this IHost host, CancellationToken cancellationToken = default)
    {
        var database = host.Services.GetRequiredService<BookingDatabase>();
        foreach (var migrated in host.Services.GetServices<MigratedContext>())
        {
            await using var scope = host.Services.CreateAsyncScope();
            await database.MigrateAsync((DbContext)scope.ServiceProvider.GetRequiredService(migrated.ContextType), cancellationToken);
        }
    }
}
