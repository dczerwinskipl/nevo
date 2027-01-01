using NEvo.Messaging.Context;

namespace NEvo.Messaging.Cqrs.Commands;

public interface ICommandHandler<in TMessage> where TMessage : Command
{
    Task<Either<Exception, Unit>> HandleAsync(TMessage message, IMessageContext messageContext, CancellationToken cancellationToken);
}

public interface ICommandHandler<in TCommand, TResult> where TCommand : Command<TResult>
{
    Task<Either<Exception, TResult>> HandleAsync(TCommand command, IMessageContext messageContext, CancellationToken cancellationToken);
}
