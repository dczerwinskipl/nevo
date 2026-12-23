using NEvo.Audit;

namespace NEvo.Iam;

/// <summary>
/// The bootstrap configuration (<c>Iam:Bootstrap:*</c>) is invalid: nothing was written and the host does not start. The NEvo.Audit
/// failure writer records it once (reason <c>bootstrap.validation-failed</c>) with <see cref="AuditFailureDetails"/>: the offending
/// permission ids by category (<c>unknown</c>, <c>missing</c>, <c>management</c>) and, for malformed entries, only their positions
/// in <c>Iam:Bootstrap:Grants</c>, never their raw values.
/// </summary>
public sealed class IamBootstrapValidationException : InvalidOperationException, IAuditReasonCode, IAuditFailureDetails
{
    internal IamBootstrapValidationException(IReadOnlyDictionary<string, string> details)
        : base("The IAM bootstrap configuration is invalid; nothing was written: "
               + string.Join("; ", details.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => $"{d.Key}: {d.Value}")))
    {
        AuditFailureDetails = details;
    }

    public string AuditReasonCode => "bootstrap.validation-failed";

    /// <summary>Audit-safe details: offending permission ids by category, positions of malformed entries.</summary>
    public IReadOnlyDictionary<string, string> AuditFailureDetails { get; }
}
