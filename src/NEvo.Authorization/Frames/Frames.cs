using NEvo.Core;

namespace NEvo.Authorization;

/// <summary>Trusted code only: background jobs, hosted consumers, tests.</summary>
public interface IExecutionIdentityScope
{
    /// <summary>
    /// Opens a new authorization frame (identity + its own empty memo) on the AsyncLocal frame stack.
    /// Disposing restores the previous frame unchanged (its memo included). Frames never share memos.
    /// </summary>
    IDisposable Begin(ExecutionIdentity identity);
}

/// <summary>Identity only, no grants. Throws <see cref="IdentityUnavailableException"/> at construction when there is none.</summary>
public interface ICurrentIdentity
{
    ExecutionIdentity Identity { get; }
}

/// <summary>The innermost authorization frame.</summary>
public interface IAuthorizationExecutionState
{
    Option<ExecutionIdentity> Identity { get; }

    /// <summary>Belongs to this frame only.</summary>
    AccessSnapshotMemo Memo { get; }

    /// <summary>No-op when no handler invocation is tracked.</summary>
    void RecordAccessUse(PermissionId permission);
}

public interface IAuthorizationExecutionStateProvider
{
    IAuthorizationExecutionState Current { get; }
}

internal sealed class AuthorizationFrame(Option<ExecutionIdentity> identity, AccessSnapshotMemo memo, AuthorizationFrame? parent)
    : IAuthorizationExecutionState
{
    public Option<ExecutionIdentity> Identity { get; } = identity;

    public AccessSnapshotMemo Memo { get; } = memo;

    public AuthorizationFrame? Parent { get; } = parent;

    /// <summary>Set when the frame's handle was disposed; visible to execution contexts that captured the frame.</summary>
    public volatile bool Ended;

    public void RecordAccessUse(PermissionId permission)
    {
    }
}

/// <summary>The AsyncLocal frame stack of one container.</summary>
internal sealed class AuthorizationFrameStack
{
    private readonly AsyncLocal<AuthorizationFrame?> _current = new();

    public AuthorizationFrame? Current
    {
        get
        {
            var frame = _current.Value;
            while (frame is { Ended: true })
                frame = frame.Parent;
            return frame;
        }
    }

    public void Set(AuthorizationFrame? frame) => _current.Value = frame;
}

internal sealed class ExecutionIdentityScope(AuthorizationFrameStack stack, TimeProvider timeProvider) : IExecutionIdentityScope
{
    public IDisposable Begin(ExecutionIdentity identity)
    {
        Check.Null(identity);
        var previous = stack.Current;
        var frame = new AuthorizationFrame(identity, new AccessSnapshotMemo(timeProvider), previous);
        stack.Set(frame);
        return new Restore(stack, frame, previous);
    }

    private sealed class Restore(AuthorizationFrameStack stack, AuthorizationFrame frame, AuthorizationFrame? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                frame.Ended = true;
                stack.Set(previous);
            }
        }
    }
}

/// <summary>Default seam: the AsyncLocal frame stack, else the DI-scope root frame created from the identity sources.</summary>
internal sealed class FrameExecutionStateProvider(
    AuthorizationFrameStack stack,
    IEnumerable<IExecutionIdentitySource> sources,
    TimeProvider timeProvider) : IAuthorizationExecutionStateProvider
{
    private readonly object _gate = new();
    private AuthorizationFrame? _root;

    public IAuthorizationExecutionState Current
    {
        get
        {
            if (stack.Current is { } frame)
                return frame;

            lock (_gate)
            {
                if (_root is not null)
                    return _root;

                var identity = sources.OrderBy(s => s.Priority)
                    .Select(s => s.TryGetIdentity())
                    .FirstOrDefault(o => o.IsSome);

                var created = new AuthorizationFrame(identity, new AccessSnapshotMemo(timeProvider), null);

                // Without an identity nothing is cached: the host may establish one later in the scope.
                if (identity.IsSome)
                    _root = created;
                return created;
            }
        }
    }
}

internal sealed class CurrentIdentity : ICurrentIdentity
{
    public CurrentIdentity(IAuthorizationExecutionStateProvider provider)
        => Identity = Check.Null(provider).Current.Identity.IfNone(
            () => throw new IdentityUnavailableException("No execution identity is established for this execution."));

    public ExecutionIdentity Identity { get; }
}
