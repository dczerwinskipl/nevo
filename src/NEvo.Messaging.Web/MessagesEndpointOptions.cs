using System.Text.Json;
using LanguageExt;
using Microsoft.AspNetCore.Http;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Web;

/// <summary>What the endpoints of <c>MapMessagesEndpoints</c> do beyond their defaults.</summary>
public sealed class MessagesEndpointOptions
{
    private readonly Dictionary<Type, Func<IMessageProcessor, IMessage, IMessageContext, CancellationToken, Task<Either<Exception, IResult>>>> _queries = [];

    /// <summary>
    /// An event without a handler in this host is a failure instead of a silent success, so that the sender keeps it.
    /// Default: false.
    /// </summary>
    public bool RejectEventsWithoutHandler { get; set; }

    /// <summary>Lets <c>/dispatch</c> answer this query. Queries that are not listed are refused.</summary>
    /// <remarks>The host does not start when TResult, its elements or their public properties are Option or Either.</remarks>
    /// <exception cref="InvalidOperationException">The result cannot travel between hosts.</exception>
    public MessagesEndpointOptions AcceptQuery<TQuery, TResult>() where TQuery : Query<TResult>
    {
        QueryResults.EnsureCanTravel(typeof(TQuery), typeof(TResult));
        _queries[typeof(TQuery)] = async (processor, message, context, cancellationToken) =>
        {
            var result = await processor.ProcessMessageAsync<TResult>((TQuery)message, context, cancellationToken);

            // Web JSON whatever the host configures, and written here, so that /dispatch also answers an error of writing.
            return result.Map(value => Results.Bytes(
                JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web), "application/json; charset=utf-8"));
        };
        return this;
    }

    internal Task<Either<Exception, IResult>>? TryAnswerQuery(IMessageProcessor processor, IMessage message, IMessageContext context, CancellationToken cancellationToken)
        => _queries.TryGetValue(message.GetType(), out var answer)
            ? answer(processor, message, context, cancellationToken)
            : null;
}
