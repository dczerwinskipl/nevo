using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Outbox;
using Status = NEvo.Messaging.EntityFramework.Models.OutboxMessage.OutboxMessageStatus;

namespace NEvo.Messaging.EntityFramework;

/// <summary>The worker of the outbox delivery. It never ends with an error, so the host keeps running.</summary>
internal sealed class OutboxDeliveryHostedService(
    OutboxDeliveryProcessor processor,
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxDeliveryOptions> options,
    ILogger<OutboxDeliveryHostedService> logger,
    TimeProvider? timeProvider = null) : BackgroundService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The start of the host does not wait for the database.
        await Task.Yield();
        await Task.WhenAll(processor.RunAsync(stoppingToken), WarnAboutRowsWithoutTransportAsync(stoppingToken));
    }

    /// <summary>Once, as soon as the table can be read.</summary>
    private async Task WarnAboutRowsWithoutTransportAsync(CancellationToken stopping)
    {
        var known = (await processor.GetReceiversAsync()).ToList();
        for (var failures = 0; !stopping.IsCancellationRequested; failures++)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var waiting = await scope.ServiceProvider.GetRequiredService<IOutboxDbContext>().OutboxMessages
                    .AsNoTracking()
                    // The empty receiver marks the rows of an application that delivers by itself.
                    .Where(m => m.Status == Status.Created && m.Receiver != string.Empty && !known.Contains(m.Receiver))
                    .GroupBy(m => m.Receiver)
                    .Select(g => new { Receiver = g.Key, Count = g.Count() })
                    .ToListAsync(stopping);

                foreach (var rows in waiting)
                {
                    logger.LogWarning("{Count} outbox rows wait for the receiver '{Receiver}', which has no IOutboxTransport.", rows.Count, rows.Receiver);
                }

                return;
            }
            catch (Exception exception) when (!stopping.IsCancellationRequested)
            {
                logger.LogDebug(exception, "The outbox cannot be checked for rows without a transport yet.");
                await Task.Delay(OutboxBackoff.Pause(failures, options.Value.MaxPause), _timeProvider, stopping)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (Exception) when (stopping.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
