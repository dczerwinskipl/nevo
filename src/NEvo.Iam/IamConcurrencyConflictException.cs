using NEvo.Audit;
using NEvo.Transactions;

namespace NEvo.Iam;

/// <summary>Another operation changed the role after this one read it; nothing was saved. Send the command again.</summary>
/// <remarks>
/// The command is not retried inside the operation. A new dispatch, in a new scope, passes authorization and every validation
/// against the current state.
/// </remarks>
public sealed class IamConcurrencyConflictException(string roleId, Exception innerException)
    : ConcurrencyConflictException($"Role '{roleId}' was changed by another operation; nothing was saved. Send the command again.", innerException), IAuditReasonCode
{
    public string RoleId { get; } = roleId;

    public string AuditReasonCode => "concurrency-conflict";
}
