using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NEvo.Messaging.Outbox;

/// <summary>Runs one delivery loop per <see cref="IOutboxTransport"/>, so that a slow receiver does not delay another one.</summary>
internal sealed class OutboxDeliveryProcessor(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxDeliveryOptions> options,
    ILogger<OutboxDeliveryProcessor> logger,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyList<string>> GetReceiversAsync()
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return scope.ServiceProvider.GetServices<IOutboxTransport>().Select(t => t.Receiver).ToList();
    }

    /// <summary>Delivers until <paramref name="stopping"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken stopping)
    {
        var receivers = await GetReceiversAsync();
        await Task.WhenAll(receivers.Select(receiver => Task.Run(
            () => new OutboxReceiverLoop(receiver, scopeFactory, options.Value, _timeProvider, logger).RunAsync(stopping),
            CancellationToken.None)));
    }
}
