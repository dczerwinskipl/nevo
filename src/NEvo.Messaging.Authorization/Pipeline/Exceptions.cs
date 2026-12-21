using NEvo.Authorization;

namespace NEvo.Messaging.Authorization;

/// <summary>An inbound message carried reserved <c>nevo-auth-*</c> headers; delegated identity is never accepted from a transport.</summary>
public sealed class DelegationRejectedException() : UnauthorizedAccessException("Delegated identity headers are not accepted.");

/// <summary>
/// The scoped-access guard found a handler invocation that required a scoped permission without checking it against the
/// message and without consulting it. The message names only the permission id.
/// </summary>
public sealed class ScopedAccessNotEnforcedException(PermissionId permission)
    : InvalidOperationException($"Scoped permission '{permission}' was required but neither checked against the message nor consulted by the handler.")
{
    public PermissionId Permission { get; } = permission;
}
