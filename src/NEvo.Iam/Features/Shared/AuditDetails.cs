using NEvo.Authorization;

namespace NEvo.Iam.Features;

/// <summary>Builds the details of the success records the command slices write through <c>IAuditLog</c>.</summary>
internal static class AuditDetails
{
    public static IReadOnlyDictionary<string, string> Of(params (string Key, string Value)[] details)
        => details.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal);

    public static string Ids(IEnumerable<PermissionDescriptor> permissions) => Ids(permissions.Select(p => p.Id.Value));

    public static string Ids(IEnumerable<string> permissions) => string.Join(",", permissions.Order(StringComparer.Ordinal));
}
