using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Web.Tests;

public class AddRestMessageDispatcherTests
{
    public record ListedQuery : Query<string>;

    public class ListedQueryHandler : IQueryHandler<ListedQuery, string>
    {
        public Task<Either<Exception, string>> HandleAsync(ListedQuery query, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, string>>("local");
    }

    // Changes on purpose (F9): today the registration of a query type has no effect.
    [Fact]
    public async Task QueryTypeGivenToTheDispatcher_IsStillHandledInProcess()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMessages();
        services.AddQueries();
        services.AddScoped<ListedQueryHandler>();
        services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(ListedQueryHandler)));
        // Nothing listens there: a call over REST could not answer "local".
        services.AddRestMessageDispatcher(c => c.BaseAddress = new Uri("http://127.0.0.1:1"), typeof(ListedQuery));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(new ListedQuery(), CancellationToken.None);

        result.Match(Right: value => value, Left: ex => ex.Message).Should().Be("local");
    }
}
