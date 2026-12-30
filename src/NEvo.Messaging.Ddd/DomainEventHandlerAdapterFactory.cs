using Microsoft.Extensions.Logging;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Ddd;

/// <summary>Registers an <see cref="IDomainEventHandler{TEvent}"/> as a handler of the message that carries its event.</summary>
internal sealed class DomainEventHandlerAdapterFactory(ILogger<MessageHandlerAdapter> logger) : IMessageHandlerFactory
{
    public Type ForInterface => typeof(IDomainEventHandler<>);

    public IMessageHandler Create(MessageHandlerDescription messageHandlerDescription)
        => new MessageHandlerAdapter(messageHandlerDescription, logger);

    public IEnumerable<MessageHandlerDescription> GetMessageHandlerDescriptions(Type handlerType, Type handlerInterface)
    {
        var eventType = handlerInterface.GetGenericArguments()[0];
        yield return new MessageHandlerDescription(
            Key: $"{handlerType.FullName}-{eventType}",
            HandlerType: handlerType,
            MessageType: typeof(DomainEventMessage<>).MakeGenericType(eventType),
            InterfaceType: handlerInterface,
            ReturnType: typeof(Unit),
            Method: InterfaceMethodResolver.Resolve(handlerType, handlerInterface, "HandleAsync"));
    }
}
