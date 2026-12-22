using System.Collections.Concurrent;
using System.Reflection;
using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Authorization.Extensibility;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Enforces <c>[RequirePermission&lt;T&gt;]</c> of the message type and the handler method (AND) at
/// <see cref="MessageProcessingHandlerStage.Authorization"/>, for every handler invocation and attempt. Without requirements it
/// calls <c>next</c> and never contacts the access provider.
/// </summary>
public sealed class PermissionEnforcementMiddleware : IMessageProcessingHandlerMiddleware
{
    private static readonly ConcurrentDictionary<Type, Func<PermissionRequest, IMessage, CancellationToken, Task<Either<Exception, Unit>>>> MessageChecks = new();
    private static readonly MethodInfo EnsureMethod = typeof(PermissionEnforcementMiddleware)
        .GetMethod(nameof(EnsureMessageAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly IAuthorizer _authorizer;
    private readonly IAuthorizationExecutionStateProvider _states;
    private readonly BindingRegistry _bindings;

    internal PermissionEnforcementMiddleware(IAuthorizer authorizer, IAuthorizationExecutionStateProvider states, BindingRegistry bindings)
    {
        _authorizer = Check.Null(authorizer);
        _states = Check.Null(states);
        _bindings = Check.Null(bindings);
    }

    public async Task<Either<Exception, object>> ExecuteAsync(IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var previous = context.GetFeature<HandlerAccessTracking>();
        var previousLink = context.GetFeature<HandlerInvocationLink>();
        var tracking = new HandlerAccessTracking();
        context.SetFeature(tracking);
        context.SetFeature(new HandlerInvocationLink(tracking));
        try
        {
            var requirements = PermissionRequirements.Collect(message.GetType(), messageHandler.HandlerDescription.Method);
            if (requirements.Count > 0)
            {
                // The tracker is inactive here: the middleware's own checks never count as consultation by the handler.
                var failure = await EnforceAsync(requirements, message, tracking, cancellationToken);
                if (failure is not null)
                {
                    return failure;
                }
            }

            tracking.Activate();
            return await next();
        }
        finally
        {
            context.SetFeature(previous);
            context.SetFeature(previousLink);
        }
    }

    private async Task<Exception?> EnforceAsync(IReadOnlyList<PermissionDescriptor> requirements, IMessage message, HandlerAccessTracking tracking, CancellationToken cancellationToken)
    {
        var hasMessageBinding = _bindings.Find(message.GetType()) is not null;
        foreach (var requirement in requirements)
        {
            if (_states.Current.Identity.IsNone)
            {
                return new IdentityUnavailableException("No execution identity is established for this execution.");
            }

            var request = _authorizer.For(requirement);
            var outcome = hasMessageBinding
                ? await MessageChecks.GetOrAdd(message.GetType(), CreateMessageCheck)(request, message, cancellationToken)
                : await request.EnsureGrantedAsync(cancellationToken);

            if (outcome.TryGetLeft(out var failure))
            {
                return failure;
            }

            if (hasMessageBinding)
            {
                tracking.RecordMessageChecked(requirement.Id);
            }
        }

        return null;
    }

    private static Func<PermissionRequest, IMessage, CancellationToken, Task<Either<Exception, Unit>>> CreateMessageCheck(Type messageType)
        => (Func<PermissionRequest, IMessage, CancellationToken, Task<Either<Exception, Unit>>>)EnsureMethod
            .MakeGenericMethod(messageType)
            .CreateDelegate(typeof(Func<PermissionRequest, IMessage, CancellationToken, Task<Either<Exception, Unit>>>));

    private static Task<Either<Exception, Unit>> EnsureMessageAsync<TMessage>(PermissionRequest request, IMessage message, CancellationToken cancellationToken)
        => request.EnsureAsync((TMessage)message, cancellationToken);
}

internal static class EitherFailure
{
    public static bool TryGetLeft<T>(this Either<Exception, T> either, out Exception failure)
    {
        Exception? left = null;
        either.IfLeft(e => left = e);
        failure = left!;
        return left is not null;
    }
}
