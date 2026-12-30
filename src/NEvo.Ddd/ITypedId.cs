namespace NEvo.Ddd;

/// <summary>
/// The contract of a strongly typed id. Its text is its plain value.
/// </summary>
/// <remarks>
/// <para>
/// Implement it with a <c>readonly record struct</c> and override <c>ToString() => Value.ToString()!</c> in it.
/// The contract covers <see cref="IFormattable"/>, which interpolation uses, but it cannot replace the
/// <c>ToString()</c> of a struct: without the override <c>"text" + id</c> shows the record text.
/// </para>
/// <para>It does not implement <see cref="IComparable"/>: sort in-memory collections by <see cref="Value"/>.</para>
/// </remarks>
public interface ITypedId<TSelf, TValue> : IFormattable
    where TSelf : struct, ITypedId<TSelf, TValue>
    where TValue : notnull
{
    /// <summary>The plain value.</summary>
    TValue Value { get; }

    /// <summary>Creates the id from its plain value.</summary>
    static abstract TSelf From(TValue value);

    string IFormattable.ToString(string? format, IFormatProvider? formatProvider) => Value.ToString()!;
}
