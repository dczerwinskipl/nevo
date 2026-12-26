namespace NEvo.Iam.Management;

internal static class EitherParts
{
    /// <summary>Splits an <see cref="Either{L, R}"/> for early returns: true with the error on <c>Left</c>, false with the value on <c>Right</c>.</summary>
    public static bool Failed<T>(this Either<Exception, T> either, out Exception error, out T value)
    {
        Exception? left = null;
        T? right = default;
        either.Match(Right: r => { right = r; }, Left: l => { left = l; });
        error = left!;
        value = right!;
        return left is not null;
    }
}
