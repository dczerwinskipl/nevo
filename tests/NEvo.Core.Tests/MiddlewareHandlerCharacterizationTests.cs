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

    private sealed class RecordingMiddleware(string name, List<string> log) : IMiddleware<string, string>
    {
        public Task<string> ExecuteAsync(string input, Func<Task<string>> next, CancellationToken cancellationToken)
        {
            log.Add(name);
            return next();
        }
    }
}
