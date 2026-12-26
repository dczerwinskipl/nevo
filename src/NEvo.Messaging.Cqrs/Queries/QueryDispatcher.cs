using Microsoft.Extensions.Options;
using NEvo.Messaging.Context;
using NEvo.Messaging.Dispatching.External;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Cqrs.Queries;

public class QueryDispatcher(
    IMessageProcessor messageProcessor,
    IMessageContextAccessor messageContextAccessor,
    IMessageContextProvider messageContextProvider
) : IQueryDispatcher
{
    private readonly IEnumerable<IExternalMessageDispatchStrategy> _externalStrategies = [];
    private readonly QueryDispatchStrategyConfiguration _configuration = new();

    public QueryDispatcher(
        IMessageProcessor messageProcessor,
        IMessageContextAccessor messageContextAccessor,
        IMessageContextProvider messageContextProvider,
        IEnumerable<IExternalMessageDispatchStrategy> externalMessageDispatchStrategies,
        IOptions<QueryDispatchStrategyConfiguration> options
    ) : this(messageProcessor, messageContextAccessor, messageContextProvider)
    {
        _externalStrategies = externalMessageDispatchStrategies;
        _configuration = options.Value;
    }

    public Task<Either<Exception, TResult>> DispatchAsync<TResult>(Query<TResult> query, CancellationToken cancellationToken)
    {
        messageContextAccessor.MessageContext ??= messageContextProvider.CreateContext();

        var external = _configuration.ExternalTypes.Contains(query.GetType())
            ? _externalStrategies.FirstOrDefault(strategy => strategy.ShouldApply(query))
            : null;

        return external is null
            ? messageProcessor.ProcessMessageAsync(query, messageContextAccessor.MessageContext, cancellationToken)
            : external.DispatchAsync(query, messageContextAccessor.MessageContext, cancellationToken);
    }
}
