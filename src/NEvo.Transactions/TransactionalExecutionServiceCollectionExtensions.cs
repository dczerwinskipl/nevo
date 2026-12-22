using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NEvo.Core;
using NEvo.Transactions;
using NEvo.Transactions.Engine;
using NEvo.Transactions.Extensibility;

namespace Microsoft.Extensions.DependencyInjection;

public static class TransactionalExecutionServiceCollectionExtensions
{
    /// <summary>
    /// Registers the transaction engine, <see cref="ITransactionalExecutor"/>, the injectable <see cref="ITransactionContext"/>,
    /// <see cref="IExecutionScopeAccessor"/> and <see cref="TransactionalOptions"/> (one instance shared by direct execution and
    /// Messaging). Idempotent: a repeated call only applies <paramref name="configure"/> to the same options instance.
    /// Called by <c>AddEntityFrameworkTransactions&lt;T&gt;()</c> and <c>AddTransactionalMessaging()</c>. An
    /// <see cref="ITransactionProvider"/> is registered separately (for example by <c>AddEntityFrameworkTransactions</c>).
    /// </summary>
    public static IServiceCollection AddTransactionalExecution(this IServiceCollection services, Action<TransactionalOptions>? configure = null)
    {
        Check.Null(services);

        var options = services.FirstOrDefault(d => d.ServiceType == typeof(TransactionalOptions))?.ImplementationInstance as TransactionalOptions;
        if (options is null)
        {
            options = new TransactionalOptions();
            services.AddSingleton(options);
        }

        configure?.Invoke(options);

        services.TryAddSingleton(sp => new TransactionEngine(
            sp.GetRequiredService<TransactionalOptions>(),
            sp.GetServices<IExecutionLifecycleObserver>(),
            sp.GetService<ILogger<TransactionEngine>>()));
        services.TryAddScoped<ExecutionServiceScopeToken>();
        services.TryAddScoped<ITransactionalExecutor>(sp => new TransactionalExecutor(sp.GetRequiredService<TransactionEngine>(), sp));
        services.TryAddScoped<ITransactionContext>(sp => new ScopedTransactionContext(sp));
        services.TryAddSingleton<IExecutionScopeAccessor, ExecutionScopeAccessor>();
        return services;
    }
}
