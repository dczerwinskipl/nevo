using NEvo.Authorization;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Guard bookkeeping of ONE handler invocation attempt: which permissions were checked against the message and which were
/// consulted by handler code. Pushed and restored by <see cref="PermissionEnforcementMiddleware"/> (stack semantics) and never
/// copied to child contexts. A tracker that was not pushed by an invocation is inactive and records nothing.
/// </summary>
internal sealed class HandlerAccessTracking : INonInheritableMessageContextFeature
{
    private readonly object _gate = new();
    private readonly HashSet<PermissionId> _messageChecked = [];
    private readonly HashSet<PermissionId> _consulted = [];
    private bool _active;

    public HandlerAccessTracking()
    {
    }

    /// <summary>True for a tracker pushed by an invocation once its own enforcement is done.</summary>
    public bool IsActive
    {
        get
        {
            lock (_gate)
                return _active;
        }
    }

    public void Activate()
    {
        lock (_gate)
            _active = true;
    }

    public void RecordConsulted(PermissionId permission)
    {
        lock (_gate)
        {
            if (_active)
                _consulted.Add(permission);
        }
    }

    public void RecordMessageChecked(PermissionId permission)
    {
        lock (_gate)
            _messageChecked.Add(permission);
    }

    public bool IsEnforced(PermissionId permission)
    {
        lock (_gate)
            return _messageChecked.Contains(permission) || _consulted.Contains(permission);
    }

    public bool IsMessageChecked(PermissionId permission)
    {
        lock (_gate)
            return _messageChecked.Contains(permission);
    }
}

/// <summary>
/// Inheritable pointer from a context to the tracker of the handler invocation that is currently running, so a continuation
/// in an isolated child context (handler-level <c>RequiresNew</c>/<c>Suppress</c> transaction) keeps the same tracking. Nested
/// messages push their own tracker in the context they run in, which takes precedence; retry attempts and parallel handlers
/// are created outside the invocation and never see it.
/// </summary>
internal sealed class HandlerInvocationLink
{
    public HandlerInvocationLink()
    {
    }

    public HandlerInvocationLink(HandlerAccessTracking tracker) => Tracker = tracker;

    public HandlerAccessTracking? Tracker { get; }
}

internal static class HandlerAccessTrackingExtensions
{
    /// <summary>The active tracker of the invocation running in <paramref name="context"/>, if any.</summary>
    public static HandlerAccessTracking? ActiveTracker(this IMessageContext context)
    {
        var own = context.GetFeature<HandlerAccessTracking>();
        if (own.IsActive)
            return own;
        var linked = context.GetFeature<HandlerInvocationLink>().Tracker;
        return linked is { IsActive: true } ? linked : null;
    }
}
