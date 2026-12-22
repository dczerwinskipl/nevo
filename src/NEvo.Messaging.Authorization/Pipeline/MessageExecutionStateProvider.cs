using LanguageExt;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Authorization.Extensibility;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Replaces the default seam provider: the same AsyncLocal frame stack, then the frame established for the message
/// (<see cref="AuthorizationFeature"/>), then the scope's default root frame; and the top <see cref="HandlerAccessTracking"/> of the
/// current message context as the recording sink.
/// </summary>
internal sealed class MessageExecutionStateProvider(
    AuthorizationFrameStack stack,
    IEnumerable<IExecutionIdentitySource> sources,
    TimeProvider timeProvider,
    IMessageContextAccessor accessor) : IAuthorizationExecutionStateProvider
{
    private readonly FrameExecutionStateProvider _default = new(stack, sources, timeProvider);

    public IAuthorizationExecutionState Current
    {
        get
        {
            var tracker = accessor.MessageContext?.ActiveTracker();
            var feature = accessor.MessageContext?.GetFeature<AuthorizationFeature>();
            IAuthorizationExecutionState state = InnermostFrame
                ?? (feature is { IsEstablished: true } ? new FeatureState(feature) : _default.Current);
            return tracker is not null ? new TrackingState(state, tracker) : state;
        }
    }

    /// <summary>The innermost frame of the AsyncLocal stack (<c>Begin</c>), if any.</summary>
    public IAuthorizationExecutionState? InnermostFrame => stack.Current;

    /// <summary>The scope's root frame from the identity sources (HTTP).</summary>
    public IAuthorizationExecutionState ScopeRootFrame => _default.Current;

    private sealed class FeatureState(AuthorizationFeature feature) : IAuthorizationExecutionState
    {
        public Option<ExecutionIdentity> Identity => feature.Identity;

        public AccessSnapshotMemo Memo => feature.Memo;

        public void RecordAccessUse(PermissionId permission)
        {
        }
    }

    private sealed class TrackingState(IAuthorizationExecutionState inner, HandlerAccessTracking tracker) : IAuthorizationExecutionState
    {
        public Option<ExecutionIdentity> Identity => inner.Identity;

        public AccessSnapshotMemo Memo => inner.Memo;

        public void RecordAccessUse(PermissionId permission)
        {
            inner.RecordAccessUse(permission);
            tracker.RecordConsulted(permission);
        }
    }
}
