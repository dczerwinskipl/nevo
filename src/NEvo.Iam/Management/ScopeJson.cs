using System.Text.Json;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;

namespace NEvo.Iam.Management;

/// <summary>Stored form of scope constraints: dimension → <c>{values: [...]}</c> or <c>{unrestricted: true}</c>.</summary>
internal static class ScopeJson
{
    private sealed record Wire(string[]? Values, bool Unrestricted);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(IReadOnlyDictionary<string, ScopeConstraint> constraints)
        => JsonSerializer.Serialize(
            constraints.ToDictionary(c => c.Key, c => ToWire(c.Value), StringComparer.Ordinal), Options);

    public static IReadOnlyDictionary<string, ScopeConstraint> Deserialize(string? json)
    {
        var wire = string.IsNullOrWhiteSpace(json)
            ? new Dictionary<string, Wire>()
            : JsonSerializer.Deserialize<Dictionary<string, Wire>>(json, Options) ?? [];
        return wire.ToDictionary(c => c.Key, c => FromWire(c.Value), StringComparer.Ordinal);
    }

    public static string SerializeRestrictions(IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> restrictions)
        => JsonSerializer.Serialize(
            restrictions.ToDictionary(
                r => r.Key.Value,
                r => r.Value.ToDictionary(c => c.Key, c => ToWire(c.Value), StringComparer.Ordinal),
                StringComparer.Ordinal),
            Options);

    public static IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> DeserializeRestrictions(string? json)
    {
        var result = new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>();
        if (string.IsNullOrWhiteSpace(json))
            return result;

        var wire = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Wire>>>(json, Options) ?? [];
        foreach (var (permission, dimensions) in wire)
        {
            if (!TryParsePermission(permission, out var id))
                continue;
            result[id] = dimensions.ToDictionary(c => c.Key, c => FromWire(c.Value), StringComparer.Ordinal);
        }

        return result;
    }

    public static bool TryParsePermission(string value, out PermissionId id)
    {
        try
        {
            id = PermissionId.Parse(value);
            return true;
        }
        catch (ArgumentException)
        {
            id = default;
            return false;
        }
    }

    private static Wire ToWire(ScopeConstraint constraint) => constraint switch
    {
        ScopeConstraint.Values values => new Wire([.. values.Items.Order(StringComparer.Ordinal)], false),
        ScopeConstraint.Unrestricted => new Wire(null, true),
        _ => throw new NotSupportedException("Unknown scope constraint kind.")
    };

    private static ScopeConstraint FromWire(Wire wire)
        => wire.Unrestricted
            ? new ScopeConstraint.Unrestricted()
            : new ScopeConstraint.Values((wire.Values ?? []).ToHashSet(StringComparer.Ordinal));
}
