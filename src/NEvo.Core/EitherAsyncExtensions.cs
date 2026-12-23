using LanguageExt;
using static LanguageExt.Prelude;

namespace NEvo.Core;

public static class EitherAsyncExtensions
{
    /// <summary>
    /// Unwraps the common "found or not found" repository-read shape in one step: an
    /// existing <c>Left</c> passes through unchanged (its <c>Some</c>/<c>None</c> is
    /// never evaluated); <c>Right(Some(value))</c> becomes <c>Right(value)</c>;
    /// <c>Right(None)</c> becomes <c>Left</c> via the supplied <paramref name="onNone"/>
    /// factory.
    /// </summary>
    public static EitherAsync<TLeft, TRight> RequireSome<TLeft, TRight>(
        this EitherAsync<TLeft, Option<TRight>> source,
        Func<TLeft> onNone
    ) => source.Bind(option => option.Match(
        Some: value => RightAsync<TLeft, TRight>(value),
        None: () => LeftAsync<TLeft, TRight>(onNone())
    ));

    /// <summary>
    /// The same unwrapping for a <c>Task&lt;Either&lt;TLeft, Option&lt;TRight&gt;&gt;&gt;</c> (the shape of a single-row read):
    /// <c>Left</c> passes through without calling <paramref name="onNone"/>, <c>Right(Some(value))</c> becomes
    /// <c>Right(value)</c> and <c>Right(None)</c> becomes <c>Left(onNone())</c>.
    /// </summary>
    public static async Task<Either<TLeft, TRight>> RequireSome<TLeft, TRight>(
        this Task<Either<TLeft, Option<TRight>>> source,
        Func<TLeft> onNone
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(onNone);

        var either = await source.ConfigureAwait(false);
        return either.Bind(option => option.Match(
            Some: value => Either<TLeft, TRight>.Right(value),
            None: () => Either<TLeft, TRight>.Left(onNone())));
    }
}
