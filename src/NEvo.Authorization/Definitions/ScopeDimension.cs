using System.Globalization;
using System.Text.RegularExpressions;

namespace NEvo.Authorization;

public abstract class ScopeDimension
{
    private static readonly Regex Format = new(@"^[a-z][a-z0-9-]*\z", RegexOptions.CultureInvariant);

    protected ScopeDimension(string id)
    {
        if (id is null || !Format.IsMatch(id))
            throw new ArgumentException($"Invalid scope dimension id '{id}'. Expected lowercase letters, digits and '-'.", nameof(id));
        Id = id;
    }

    public string Id { get; }

    public abstract Type ValueType { get; }

    /// <summary>Fails closed: dimensions without a parser (not a ScopeDimension{T}) accept no values. True when the wire value can be parsed into <see cref="ValueType"/> (invariant culture).</summary>
    internal virtual bool IsValidWireValue(string? value) => false;
}

public sealed class ScopeDimension<T>(string id) : ScopeDimension(id) where T : IParsable<T>
{
    public override Type ValueType => typeof(T);

    internal override bool IsValidWireValue(string? value) => TryParse(value, out _);

    internal bool TryParse(string? value, out T result)
    {
        if (value is not null && T.TryParse(value, CultureInfo.InvariantCulture, out var parsed) && parsed is not null)
        {
            result = parsed;
            return true;
        }

        result = default!;
        return false;
    }

    /// <summary>Formats a value to its invariant wire representation.</summary>
    internal string ToWire(T value) => value switch
    {
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value?.ToString() ?? throw new ArgumentNullException(nameof(value))
    };
}
