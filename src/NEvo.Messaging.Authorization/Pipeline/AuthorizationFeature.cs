using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Inheritable context feature: references the authorization frame of this processing (identity plus that frame's
/// snapshot memo). Child contexts (retry attempts, nested and in-process messages on the same frame) share it, and it never
/// holds per-invocation state. It is created without any provider call: the memo stays empty until the first
/// permission-based need.
/// </summary>
public sealed class AuthorizationFeature
{
    private readonly AccessSnapshotMemo? _memo;

    /// <summary><see cref="IMessageContext.GetFeature{T}"/> requires a parameterless constructor; such an instance is not established.</summary>
    public AuthorizationFeature()
    {
    }

    internal AuthorizationFeature(Option<ExecutionIdentity> identity, AccessSnapshotMemo memo)
    {
        Identity = identity;
        _memo = memo;
    }

    /// <summary>Whether the authorization context middleware installed this feature for a frame.</summary>
    internal bool IsEstablished => _memo is not null;

    public Option<ExecutionIdentity> Identity { get; }

    /// <summary>The frame's memo; empty until the first permission-based need.</summary>
    public AccessSnapshotMemo Memo => _memo ?? throw new InvalidOperationException("The authorization context has not been established for this message context.");
}
