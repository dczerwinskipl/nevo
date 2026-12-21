namespace NEvo.Iam;

/// <summary>The single IAM persistence boundary (DEC-18).</summary>
public static class IamPersistence
{
    /// <summary>The NEvo transaction coordinator store key of <see cref="IamDbContext"/>.</summary>
    public const string StoreKey = "nevo-iam";

    /// <summary>The database schema of every IAM entity.</summary>
    internal const string Schema = "iam";
}

/// <summary>A security-managed write outside the boundary: no open IAM operation or no coordinator transaction.</summary>
public sealed class IamTransactionRequiredException(string message) : InvalidOperationException(message);

/// <summary>An independent begin or commit, raw SQL or a write the current transaction mode does not allow.</summary>
public sealed class IamTransactionGuaranteeException(string message) : InvalidOperationException(message);

/// <summary>An IAM operation changed security-managed state without a success audit record of its own.</summary>
public sealed class IamAuditMissingException(string operation)
    : InvalidOperationException($"IAM operation '{operation}' changed security-managed state without a success audit record of its own.");

/// <summary>A rejected IAM persistence configuration, detected at startup.</summary>
public sealed class IamPersistenceConfigurationException(string message) : InvalidOperationException(message);

/// <summary>A principal reference: <c>Kind</c> is <c>user</c>, <c>service</c> or <c>system</c>; (Kind, Id) is the key.</summary>
public sealed record SubjectRef(string Kind, string Id)
{
    public override string ToString() => $"{Kind}:{Id}";
}
