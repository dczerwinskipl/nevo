using LanguageExt;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Opt-in development and test guard at <c>MessageProcessingHandlerStage.Inbox + 50</c>: inside the handler transaction and the
/// handler inbox, so a duplicate delivery never reaches it and a violation rolls back and leaves the inbox unregistered.
/// After a successful handler it fails an invocation whose required scoped permission was neither checked against the message nor
/// consulted. A context that carries no active invocation tracker (a handler-level isolated child context) is not tracked.
/// Without an active transaction the failure still fails the message but nothing is rolled back.
/// </summary>
public sealed class ScopedAccessGuardMiddleware : IMessageProcessingHandlerMiddleware
{
    /// <summary>Handler-level order of the guard.</summary>
    public const int Order = MessageProcessingHandlerStage.Inbox + 50;

    public async Task<Either<Exception, object>> ExecuteAsync(IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var result = await next();
        if (result.IsLeft)
        {
            return result;
        }

        var tracking = context.GetFeature<HandlerAccessTracking>();
        if (!tracking.IsActive)
        {
            return result;
        }

        foreach (var requirement in PermissionRequirements.Collect(message.GetType(), messageHandler.HandlerDescription.Method))
        {
            if (requirement.IsScoped && !tracking.IsEnforced(requirement.Id))
            {
                return new ScopedAccessNotEnforcedException(requirement.Id);
            }
        }

        return result;
    }
}
