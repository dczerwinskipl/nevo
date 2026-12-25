using Microsoft.Extensions.Options;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Publishing.External;
using NEvo.Messaging.Publishing.Internal;
using NEvo.Messaging.Transactions;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Outbox;

/// <summary>
/// The external publish strategy of the outbox delivery. It stores one row per receiver of the event and then runs the handlers of
/// this host. A failure to store marks the active transaction rollback-only, and no handler runs.
/// </summary>
internal sealed class OutboxDeliveryPublishStrategy(
    IOutboxDeliveryStore store,
    IMessageEnvelopeMapper messageEnvelopeMapper,
    IMessageHandlerRegistry messageHandlerRegistry,
    IInternalMessagePublishStrategy localPublishStrategy,
    IOptions<OutboxDeliveryOptions> options) : IExternalMessagePublishStrategy
{
    public async Task<Either<Exception, Unit>> PublishAsync(IMessage message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        var hasHandlers = messageHandlerRegistry.GetMessageHandlers(message.GetType()).Any();
        var stored = await StoreAsync(message, messageContext, hasHandlers, cancellationToken);

        return await stored.BindAsync(unit => hasHandlers
            ? localPublishStrategy.PublishAsync(message, messageContext, cancellationToken)
            : Task.FromResult<Either<Exception, Unit>>(unit));
    }

    private async Task<Either<Exception, Unit>> StoreAsync(IMessage message, IMessageContext messageContext, bool hasHandlers, CancellationToken cancellationToken)
    {
        Either<Exception, Unit> result;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Also for an event that stays here, so that two keys do not show only once a receiver is added.
            var key = OrderKey.Of(message);
            var receivers = options.Value.ReceiversOf(message.GetType());
            if (receivers.Count > 0)
            {
                var envelope = new MessageEnvelope(message, ReservedHeaders.Strip(messageContext.Headers).Headers);
                result = await messageEnvelopeMapper
                    .ToMessageEnvelopeDTO(envelope)
                    .BindAsync(dto => store.SaveAsync(dto with { PartitionKey = key }, receivers, cancellationToken));
            }
            else
            {
                result = hasHandlers ? Unit.Default : new EventWithoutReceiverException(message.GetType());
            }
        }
        catch (Exception exception)
        {
            result = exception;
        }

        result.IfLeft(exception => messageContext.GetActiveTransaction()?.MarkRollbackOnly(exception));
        return result;
    }
}
