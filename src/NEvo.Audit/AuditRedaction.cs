using System.Collections.Concurrent;
using System.Text.Json;

namespace NEvo.Audit;

/// <summary>Redaction of audit detail values (built-in fragments plus <see cref="AuditOptions.SensitiveDetailKeyFragments"/>).</summary>
public static class AuditRedaction
{
    public const string Redacted = "[redacted]";

    private static readonly string[] BuiltIn =
        ["password", "secret", "token", "key", "recovery", "code", "credential", "hash", "otp", "pin", "cookie", "certificate"];

    // Options instances of every AddNevoAudit call: IsSensitiveName is static (it is used inside registration-time predicates).
    private static readonly ConcurrentDictionary<AuditOptions, byte> Configured = new();

    internal static void Track(AuditOptions options) => Configured.TryAdd(options, 0);

    /// <summary>The built-in and configured fragment check, for predicates such as <c>RedactValuesWhen</c>.</summary>
    public static bool IsSensitiveName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (BuiltIn.Any(fragment => name.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        foreach (var options in Configured.Keys)
        {
            string[] extra;
            lock (options.SensitiveDetailKeyFragments)
            {
                extra = [.. options.SensitiveDetailKeyFragments];
            }

            if (extra.Any(fragment => fragment.Length > 0 && name.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    internal static IReadOnlyDictionary<string, string>? Apply(IReadOnlyDictionary<string, string>? details)
    {
        if (details is null || details.Count == 0)
        {
            return details;
        }

        return details.ToDictionary(pair => pair.Key, pair => IsSensitiveName(pair.Key) ? Redacted : pair.Value, StringComparer.Ordinal);
    }

    /// <summary>Serializes already-redacted details as a JSON object (null when empty). For store adapters.</summary>
    public static string? Serialize(IReadOnlyDictionary<string, string>? details)
        => Apply(details) is { Count: > 0 } redacted ? JsonSerializer.Serialize(redacted) : null;
}
