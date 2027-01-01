namespace NEvo.Messaging.EntityFramework;

/// <summary>Database row for a remembered repeatable operation. Read and written by the operation store alone.</summary>
public sealed class OperationRow
{
    internal string Caller { get; init; } = string.Empty;
    internal Guid OperationId { get; init; }
    internal string Fingerprint { get; init; } = string.Empty;
    internal DateTimeOffset ExpiresAt { get; init; }
    internal string? Code { get; init; }
    internal string? Detail { get; init; }
    internal string? Result { get; set; }
}
