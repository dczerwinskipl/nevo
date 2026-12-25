using LanguageExt;

namespace NEvo.Booking.Tests.Domain;

internal static class EitherAssertions
{
    public static TRight ShouldSucceed<TLeft, TRight>(this Either<TLeft, TRight> result) =>
        result.Match(
            Right: value => value,
            Left: refusal => throw new Xunit.Sdk.XunitException($"Refused: {refusal}"));

    public static TLeft ShouldBeRefused<TLeft, TRight>(this Either<TLeft, TRight> result) =>
        result.Match(
            Right: value => throw new Xunit.Sdk.XunitException($"Not refused: {value}"),
            Left: refusal => refusal);
}
