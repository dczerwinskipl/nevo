using Microsoft.Extensions.Logging;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Cqrs.Commands;

public class CommandHandlerAdapterFactory(ILogger<MessageHandlerAdapter> logger) : IMessageHandlerFactory
{
    public Type ForInterface => typeof(ICommandHandler<>);

    public IMessageHandler Create(MessageHandlerDescription messageHandlerDescription)
        => new MessageHandlerAdapter(messageHandlerDescription, logger);

    public IEnumerable<MessageHandlerDescription> GetMessageHandlerDescriptions(Type handlerType, Type handlerInterface)
    {
        yield return new MessageHandlerDescription(
            Key: $"{handlerType.FullName}-{handlerInterface.GetGenericArguments()[0]}",
            HandlerType: handlerType,
            MessageType: handlerInterface.GetGenericArguments()[0],
            InterfaceType: handlerInterface,
            ReturnType: typeof(Unit),
            Method: InterfaceMethodResolver.Resolve(handlerType, handlerInterface, nameof(ICommandHandler<Command>.HandleAsync))
        );
    }
}

internal sealed class CommandWithResultHandlerAdapterFactory(ILogger<MessageHandlerAdapter> logger) : IMessageHandlerFactory
{
    public Type ForInterface => typeof(ICommandHandler<,>);

    public IMessageHandler Create(MessageHandlerDescription messageHandlerDescription)
        => new MessageHandlerAdapter(messageHandlerDescription, logger);

    public IEnumerable<MessageHandlerDescription> GetMessageHandlerDescriptions(Type handlerType, Type handlerInterface)
    {
        var genericArguments = handlerInterface.GetGenericArguments();
        var commandType = genericArguments[0];
        var resultType = genericArguments[1];

        yield return new MessageHandlerDescription(
            Key: $"{handlerType.FullName}-{commandType.FullName}",
            HandlerType: handlerType,
            MessageType: commandType,
            InterfaceType: handlerInterface,
            ReturnType: resultType,
            Method: InterfaceMethodResolver.Resolve(handlerType, handlerInterface, nameof(ICommandHandler<Command<object>, object>.HandleAsync))
        );
    }
}
