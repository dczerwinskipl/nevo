using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Outbox;

namespace NEvo.Messaging.Web.Tests;

public class AddRestMessageDispatcherTests
{
    public record ListedQuery : Query<string>;

    public class ListedQueryHandler : IQueryHandler<ListedQuery, string>
    {
        public Task<Either<Exception, string>> HandleAsync(ListedQuery query, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, string>>("local");
    }

    [Fact]
    public async Task QueryTypeGivenToTheDispatcher_IsAskedOverRest_AlsoWithAHandlerHere()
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

        result.Match(Right: _ => null!, Left: ex => ex).Should().BeOfType<MessageReceiverUnavailableException>();
    }
}
