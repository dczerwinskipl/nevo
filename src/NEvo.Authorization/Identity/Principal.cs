namespace NEvo.Authorization;

/// <summary>
/// A principal identified by the pair <c>(Kind, Id)</c>. Canonical wire key: <c>user:&lt;id&gt;</c>,
/// <c>service:&lt;id&gt;</c> or <c>system:&lt;id&gt;</c>; the id is case-sensitive and may contain <c>:</c>.
/// </summary>
public sealed record Principal(PrincipalKind Kind, string Id)
{
    public PrincipalKind Kind { get; } = Enum.IsDefined(Kind)
        ? Kind
        : throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unknown principal kind.");

    public string Id { get; } = !string.IsNullOrEmpty(Id)
        ? Id
        : throw new ArgumentException("Principal id must not be empty.", nameof(Id));

    public string ToKey() => $"{Prefix(Kind)}:{Id}";

    /// <summary>Parses a canonical key. Throws <see cref="ArgumentException"/> on a malformed key.</summary>
    public static Principal ParseKey(string key)
    {
        if (key is null)
            throw new ArgumentException("Principal key must not be null.", nameof(key));

        var separator = key.IndexOf(':');
        if (separator <= 0 || separator == key.Length - 1)
            throw new ArgumentException($"Malformed principal key '{key}'. Expected '<kind>:<id>'.", nameof(key));

        var kind = key[..separator] switch
        {
            "user" => PrincipalKind.User,
            "service" => PrincipalKind.Service,
            "system" => PrincipalKind.System,
            _ => throw new ArgumentException($"Unknown principal kind in key '{key}'.", nameof(key))
        };

        return new Principal(kind, key[(separator + 1)..]);
    }

    public override string ToString() => ToKey();

    private static string Prefix(PrincipalKind kind) => kind switch
    {
        PrincipalKind.User => "user",
        PrincipalKind.Service => "service",
        _ => "system"
    };
}
