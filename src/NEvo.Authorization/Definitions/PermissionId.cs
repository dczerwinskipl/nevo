using System.Text.RegularExpressions;

namespace NEvo.Authorization;

/// <summary>A stable lowercase dotted permission id, for example <c>invoices.read</c>.</summary>
public readonly record struct PermissionId
{
    private static readonly Regex Format = new(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+\z", RegexOptions.CultureInvariant);

    private PermissionId(string value) => Value = value;

    public string Value { get; }

    internal static bool IsValid(string? value) => value is not null && Format.IsMatch(value);

    /// <summary>Throws <see cref="ArgumentException"/> when the value is not a valid id (programmer error).</summary>
    public static PermissionId Parse(string value)
        => IsValid(value)
            ? new PermissionId(value)
            : throw new ArgumentException($"Invalid permission id '{value}'. Expected lowercase dotted segments such as 'invoices.read'.", nameof(value));

    public override string ToString() => Value ?? string.Empty;
}
