namespace NEvo.Audit.Tests;

public static class TestExtensions
{
    public static Exception? LeftOrNull<T>(this Either<Exception, T> either) => either.MatchUnsafe(_ => null, e => e);
}
