namespace NEvo.Audit;

public sealed class AuditOptions
{
    /// <summary>Recorded on every record (for example the application or tool name).</summary>
    public string? ApplicationContext { get; set; }

    /// <summary>Bound of one failure-record write; the caller's token is ignored.</summary>
    public TimeSpan FailureWriteTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Added to the built-in sensitive key fragments (<see cref="AuditRedaction"/>).</summary>
    public ISet<string> SensitiveDetailKeyFragments { get; } = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
}
