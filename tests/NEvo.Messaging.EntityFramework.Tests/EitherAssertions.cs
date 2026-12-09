using LanguageExt;

namespace NEvo.Messaging.EntityFramework.Tests;

internal static class EitherAssertions
{
    public static R ExpectRight<L, R>(this Either<L, R> either) =>
        either.Match(
            right => right,
            left => throw new Xunit.Sdk.XunitException($"Expected Right, but it was Left: {left}"));

    public static L ExpectLeft<L, R>(this Either<L, R> either) =>
        either.Match(
            right => throw new Xunit.Sdk.XunitException("Expected Left, but it was Right."),
            left => left);
}
