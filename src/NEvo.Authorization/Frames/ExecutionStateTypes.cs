using NEvo.Core;

using NEvo.Authorization;

namespace NEvo.Authorization.Extensibility;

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
