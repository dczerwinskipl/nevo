namespace NEvo.Iam;

/// <summary>The single IAM persistence boundary (DEC-18).</summary>
public static class IamPersistence
{
    /// <summary>The NEvo transaction coordinator store key of <see cref="IamDbContext"/>.</summary>
    public const string StoreKey = "nevo-iam";

    /// <summary>The database schema of every IAM entity.</summary>
    internal const string Schema = "iam";
}

/// <summary>A rejected IAM persistence configuration, detected at startup.</summary>
public sealed class IamPersistenceConfigurationException(string message) : InvalidOperationException(message);

/// <summary>A principal reference: <c>Kind</c> is <c>user</c>, <c>service</c> or <c>system</c>; (Kind, Id) is the key.</summary>
public sealed record SubjectRef(string Kind, string Id)
{
    public override string ToString() => $"{Kind}:{Id}";
}
