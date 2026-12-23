using NEvo.Audit;

namespace NEvo.Iam;

/// <summary>A system role (<c>iam-administrator</c>) cannot be deleted or have its system flag changed.</summary>
public sealed class IamSystemRoleException(string roleId)
    : InvalidOperationException($"Role '{roleId}' is a system role; it cannot be deleted or changed into a regular role."), IAuditReasonCode
{
    public string RoleId { get; } = roleId;

    public string AuditReasonCode => "system-role-protected";
}
