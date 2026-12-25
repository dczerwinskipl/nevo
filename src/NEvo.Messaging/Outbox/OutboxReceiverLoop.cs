using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.Outbox;

/// <summary>
/// Delivers the stored events of one receiver: takes a batch, sends one event after the other and records what happened. Several
/// instances, also in other processes, can run for the same receiver.
/// </summary>
internal sealed class OutboxReceiverLoop(
    string receiver,
    IServiceScopeFactory scopeFactory,
    OutboxDeliveryOptions options,
    TimeProvider timeProvider,
    ILogger logger)
{
    /// <summary>So many different events in a row have to be not reached before the whole receiver is paused.</summary>
    private const int UnreachedEventsBeforePause = 3;

    private const int SettleTries = 5;
    private static readonly TimeSpan SettleRetryDelay = TimeSpan.FromMilliseconds(50);

    // Both are kept until an event arrives.
    private readonly System.Collections.Generic.HashSet<Guid> _unreached = [];
    private int _receiverPauses;

    private int _failuresInARow;

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task RunAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                var pause = await DeliverBatchAsync(stopping);
                if (pause > TimeSpan.Zero)
                {
                    await Task.Delay(pause, timeProvider, stopping);
                }
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                var pause = OutboxBackoff.Pause(_failuresInARow++, options.MaxPause);
                logger.LogError(exception, "The outbox delivery to '{Receiver}' failed and goes on in {Pause}.", receiver, pause);
                await Task.Delay(pause, timeProvider, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <returns>How long to wait before the next batch.</returns>
    private async Task<TimeSpan> DeliverBatchAsync(CancellationToken stopping)
    {
        // Not cancelled by a stop: rows that are already taken would be lost until their lease ends.
        var leased = await WithStoreAsync(store => store.LeaseAsync([receiver], options.BatchSize, options.LeaseDuration, CancellationToken.None));
        var batch = leased.Match(Right: rows => rows, Left: exception => throw new InvalidOperationException("The outbox cannot be read.", exception));
        _failuresInARow = 0;

        var held = new Queue<OutboxDelivery>(batch);
        try
        {
            var sent = 0;
            while (held.TryPeek(out var delivery))
            {
                var left = delivery.LeasedUntil - UtcNow;

                // A later row is sent only with half of the lease left, so that it is not deferred for the time others took.
                if (stopping.IsCancellationRequested || left <= TimeSpan.Zero || (sent > 0 && left < options.LeaseDuration / 2))
                {
                    break;
                }

                var pauseReceiver = await DeliverAsync(delivery, left, stopping);
                held.Dequeue();
                sent++;

                if (pauseReceiver)
                {
                    var pause = OutboxBackoff.Pause(_receiverPauses++, options.MaxPause);
                    logger.LogWarning("The receiver '{Receiver}' cannot be reached. It is paused for {Pause}.", receiver, pause);
                    return pause;
                }
            }
        }
        finally
        {
            foreach (var delivery in held)
            {
                await SettleAsync(delivery, store => store.ReleaseAsync(delivery, CancellationToken.None));
            }
        }

        return batch.Count == 0 ? options.PollInterval : TimeSpan.Zero;
    }

    /// <returns>Whether the receiver is to be paused.</returns>
    private async Task<bool> DeliverAsync(OutboxDelivery delivery, TimeSpan leaseLeft, CancellationToken stopping)
    {
        using var lease = new CancellationTokenSource(leaseLeft, timeProvider);
        using var call = CancellationTokenSource.CreateLinkedTokenSource(stopping, lease.Token);

        var result = await SendAsync(delivery, call.Token);
        if (ErrorOf(result) is not { } error)
        {
            _unreached.Clear();
            _receiverPauses = 0;
            await SettleAsync(delivery, store => store.CompleteAsync(delivery, CancellationToken.None));
            return false;
        }

        if (stopping.IsCancellationRequested)
        {
            await SettleAsync(delivery, store => store.ReleaseAsync(delivery, CancellationToken.None));
            return false;
        }

        var unavailable = error as MessageReceiverUnavailableException;

        // A call that was cancelled with the end of its lease has no result, whatever the transport returns.
        if (unavailable is not null || lease.IsCancellationRequested)
        {
            var retryAt = UtcNow + OutboxBackoff.Pause(delivery.Deferrals, options.MaxPause);
            logger.LogWarning(error, "Message {MessageId} is deferred for '{Receiver}' until {RetryAt}.", delivery.Message.MessageId, receiver, retryAt);
            await SettleAsync(delivery, store => store.DeferAsync(delivery, Describe(error), retryAt, CancellationToken.None));

            if (unavailable is not { Reached: false })
            {
                return false;
            }

            _unreached.Add(delivery.Message.MessageId);
            return _unreached.Count >= UnreachedEventsBeforePause;
        }

        await FailAsync(delivery, error);
        return false;
    }

    private async Task FailAsync(OutboxDelivery delivery, Exception error)
    {
        var attempts = delivery.Attempts + 1;
        DateTime? retryAt = attempts < options.MaxAttempts ? UtcNow + OutboxBackoff.Pause(delivery.Attempts, options.MaxPause) : null;

        if (retryAt is null)
        {
            logger.LogError(error, "Message {MessageId} ({MessageType}) for '{Receiver}' failed {Attempts} times and is set aside.",
                delivery.Message.MessageId, delivery.Message.MessageType, receiver, attempts);
        }
        else
        {
            logger.LogWarning(error, "Message {MessageId} for '{Receiver}' failed, attempt {Attempts}. Next try at {RetryAt}.",
                delivery.Message.MessageId, receiver, attempts, retryAt);
        }

        await SettleAsync(delivery, store => store.FailAsync(delivery, Describe(error), retryAt, CancellationToken.None));
    }

    /// <summary>Sends in a scope and a message context of this message alone.</summary>
    private async Task<Either<Exception, Unit>> SendAsync(OutboxDelivery delivery, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IMessageContextProvider>().CreateContext();
        foreach (var (name, value) in delivery.Message.Headers)
        {
            context.Headers[name] = value;
        }

        using var bound = scope.ServiceProvider.GetRequiredService<IMessageContextAccessor>().BeginScope(context);

        // Outside the try: a transport that cannot be built is not the fault of the event.
        var transport = scope.ServiceProvider.GetServices<IOutboxTransport>().Single(t => t.Receiver == receiver);
        try
        {
            return await transport.SendAsync(delivery.Message, cancellationToken);
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// Records an outcome, and repeats it while the lease lasts: a call can fail as a deadlock victim, and a success that is not
    /// recorded would be sent again. When every try fails, the row comes back with the end of its lease.
    /// </summary>
    private async Task SettleAsync(OutboxDelivery delivery, Func<IOutboxDeliveryStore, Task<Either<Exception, bool>>> settle)
    {
        for (var attempt = 1; ; attempt++)
        {
            Either<Exception, bool> result;
            try
            {
                result = await WithStoreAsync(settle);
            }
            catch (Exception exception)
            {
                result = exception;
            }

            if (ErrorOf(result) is not { } error)
            {
                if (result.Exists(settled => !settled))
                {
                    logger.LogWarning("The lease of message {MessageId} for '{Receiver}' has ended, so its outcome is not recorded.",
                        delivery.Message.MessageId, receiver);
                }

                return;
            }

            if (attempt >= SettleTries || UtcNow >= delivery.LeasedUntil)
            {
                logger.LogError(error, "The outcome of message {MessageId} for '{Receiver}' cannot be recorded. It is taken again after {LeasedUntil}.",
                    delivery.Message.MessageId, receiver, delivery.LeasedUntil);
                return;
            }

            await Task.Delay(SettleRetryDelay * attempt, timeProvider);
        }
    }

    private async Task<T> WithStoreAsync<T>(Func<IOutboxDeliveryStore, Task<T>> call)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await call(scope.ServiceProvider.GetRequiredService<IOutboxDeliveryStore>());
    }

    private static Exception? ErrorOf<T>(Either<Exception, T> result)
    {
        Exception? error = null;
        result.IfLeft(exception => error = exception);
        return error;
    }

    private static string Describe(Exception exception)
    {
        var parts = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            parts.Add($"{current.GetType().Name}: {current.Message}");
        }

        return string.Join(" -> ", parts);
    }
}
