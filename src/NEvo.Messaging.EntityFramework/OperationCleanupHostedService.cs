using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Operations;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework;

/// <summary>
/// Periodically removes expired repeatable operation rows in bounded batches of 500, each in its own transaction,
/// starting one hour after each row's <c>ExpiresAt</c>. Safe to run across multiple host instances simultaneously.
/// </summary>
internal sealed class OperationCleanupHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider? timeProvider = null,
    ILogger<OperationCleanupHostedService>? logger = null) : BackgroundService
{
    internal const int BatchSize = 500;
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal static readonly TimeSpan GracePeriod = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopeFactory = Check.Null(scopeFactory);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(Interval, _timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CleanOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Cleaning expired repeatable operation rows failed.");
            }
        }
    }

    internal async Task<int> CleanOnceAsync(CancellationToken cancellationToken)
    {
        var cutoff = _timeProvider.GetUtcNow() - GracePeriod;
        var totalRemoved = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using var scope = _scopeFactory.CreateAsyncScope();
            var executor = scope.ServiceProvider.GetService<ITransactionalExecutor>();
            var storeKey = ResolveStoreKey(scope.ServiceProvider);
            var batch = executor is not null
                ? await executor.ExecuteAsync<IOperationStore, int>(
                    new TransactionPolicy(TransactionPropagation.RequiresNew, StoreKey: storeKey, RetryMode: TransactionRetryMode.Disabled),
                    (store, ct) => store.RemoveAsync(cutoff, BatchSize, ct),
                    cancellationToken)
                : await scope.ServiceProvider.GetRequiredService<IOperationStore>().RemoveAsync(cutoff, BatchSize, cancellationToken);

            if (batch.IsLeft)
            {
                throw batch.Match(Right: _ => new InvalidOperationException(), Left: ex => ex);
            }

            var removed = batch.Match(Right: count => count, Left: _ => 0);
            totalRemoved += removed;

            if (removed < BatchSize)
            {
                break;
            }
        }

        return totalRemoved;
    }

    private static string? ResolveStoreKey(IServiceProvider services)
    {
        var registry = services.GetService<EfStoreRegistry>();
        var dbContext = services.GetService<IOperationDbContext>();
        return registry is not null && dbContext is not null
            ? registry.FindStoreKey(dbContext.GetType())
            : null;
    }
}
