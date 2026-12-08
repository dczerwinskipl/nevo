namespace NEvo.Core.Tests;

public class MiddlewareHandlerCharacterizationTests
{
    [Fact]
    public async Task KeepsRegistrationOrder_AndEvaluatesShouldApplyForEachInput()
    {
        var log = new List<string>();
        var handler = new MiddlewareHandler<string, string>(new List<MiddlewareConfig<string, string>>
        {
            new(new RecordingMiddleware("first", log)),
            new(new RecordingMiddleware("conditional", log), input => input == "match"),
            new(new RecordingMiddleware("last", log))
        });
        Task<string> Execute(string input) => handler.ExecuteAsync((value, _) => Task.FromResult(value), input, CancellationToken.None);

        await Execute("match");
        log.Should().Equal("first", "conditional", "last");

        log.Clear();
        await Execute("other");
        log.Should().Equal("first", "last");
    }

    [Fact]
    public async Task SortsByOrder_KeepingRegistrationOrderForEqualValues()
    {
        var log = new List<string>();
        var handler = new MiddlewareHandler<string, string>(new List<MiddlewareConfig<string, string>>
        {
            new(new RecordingMiddleware("inner-first", log), order: 20),
            new(new RecordingMiddleware("outer-first", log), order: 10),
            new(new RecordingMiddleware("inner-second", log), order: 20),
            new(new RecordingMiddleware("outer-second", log), order: 10),
            new(new RecordingMiddleware("outermost", log), order: -1)
        });

        await handler.ExecuteAsync((value, _) => Task.FromResult(value), "input", CancellationToken.None);

        log.Should().Equal("outermost", "outer-first", "outer-second", "inner-first", "inner-second");
    }

    private sealed class RecordingMiddleware(string name, List<string> log) : IMiddleware<string, string>
    {
        public Task<string> ExecuteAsync(string input, Func<Task<string>> next, CancellationToken cancellationToken)
        {
            log.Add(name);
            return next();
        }
    }
}
