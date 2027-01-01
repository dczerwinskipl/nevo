using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Operations;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Resolves the caller key (<see cref="Principal.ToKey"/>) for repeatable operations after permission enforcement (stage 200),
/// and refuses any repeatable message whose required scoped permission was not enforced against the message itself.
/// </summary>
internal sealed class AuthorizationOperationCaller(IAuthorizationExecutionStateProvider states) : IOperationCaller
{
    private readonly IAuthorizationExecutionStateProvider _states = Check.Null(states);

    public Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context)
    {
        Check.Null(handler);
        Check.Null(message);
        Check.Null(context);

        var tracking = context.ActiveTracker();
        foreach (var requirement in PermissionRequirements.Collect(message.GetType(), handler.HandlerDescription.Method))
        {
            if (requirement.IsScoped && !(tracking?.IsMessageChecked(requirement.Id) ?? false))
            {
                return new InvalidOperationException(
                    $"Repeatable message '{message.GetType().FullName}' requires scoped permission '{requirement.Id}' without a message binding. " +
                    $"Register a binding for '{message.GetType().Name}' so authorization runs before operation lookup.");
            }
        }

        return _states.Current.Identity.Match(
            Some: identity => Either<Exception, string>.Right(identity.Effective.ToKey()),
            None: () => new IdentityUnavailableException("No execution identity is established for this execution."));
    }
}
