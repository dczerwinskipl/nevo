using LanguageExt;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Establishes the authorization context of a message at <see cref="MessageProcessingStage.Authorization"/> without any provider
/// call and without reading headers. An existing <see cref="AuthorizationFeature"/> whose frame is the innermost frame is reused;
/// a differing innermost frame (a message dispatched inside <c>Begin(B)</c>) gets its own feature for this processing and the
/// previous one is restored afterwards; otherwise a frame is opened from the identity source (HTTP), holding <c>None</c> when
/// there is no identity.
/// </summary>
public sealed class AuthorizationContextMiddleware : IMessageProcessingMiddleware
{
    private readonly MessageExecutionStateProvider _states;

    internal AuthorizationContextMiddleware(MessageExecutionStateProvider states) => _states = Check.Null(states);

    public async Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var current = context.GetFeature<AuthorizationFeature>();
        var frame = _states.InnermostFrame;

        if (current.IsEstablished && (frame is null || ReferenceEquals(frame.Memo, current.Memo)))
        {
            return await next();
        }

        var state = frame ?? _states.ScopeRootFrame;
        context.SetFeature(new AuthorizationFeature(state.Identity, state.Memo));
        try
        {
            return await next();
        }
        finally
        {
            context.SetFeature(current);
        }
    }
}
