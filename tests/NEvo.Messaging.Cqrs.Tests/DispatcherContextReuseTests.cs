using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Cqrs.Tests;

// CURRENT BEHAVIOR: dispatchers use `IMessageContextAccessor.MessageContext ??=`, so nested dispatch
// shares one IMessageContext. A Task that introduces child contexts is expected to update these tests.
public class DispatcherContextReuseTests
{
    [Fact]
    public async Task NestedCommandEventAndQueryDispatch_InOneScope_SharesOneMessageContext()
    {
        var contexts = new List<IMessageContext>();
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton(contexts);
        services.AddMessages();
        services.AddCommands();
        services.AddEvents();
        services.AddQueries();
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(OuterCommandHandler));
            o.Handlers.Add(typeof(NestedEventHandler));
            o.Handlers.Add(typeof(NestedQueryHandler));
        });
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>()
            .DispatchAsync(new OuterCommand(), CancellationToken.None);

        result.Should().BeRight();
        contexts.Should().HaveCount(3);
        contexts.Distinct().Should().ContainSingle();
    }

    private record OuterCommand : Command;
    private record NestedEvent : Event;
    private record NestedQuery : Query<int>;

    private class OuterCommandHandler(List<IMessageContext> contexts, IEventPublisher eventPublisher) : ICommandHandler<OuterCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(OuterCommand message, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            contexts.Add(messageContext);
            return eventPublisher.PublishAsync(new NestedEvent(), cancellationToken);
        }
    }

    private class NestedEventHandler(List<IMessageContext> contexts, IQueryDispatcher queryDispatcher) : IEventHandler<NestedEvent>
    {
        public async Task<Either<Exception, Unit>> HandleAsync(NestedEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            contexts.Add(messageContext);
            var result = await queryDispatcher.DispatchAsync(new NestedQuery(), cancellationToken);
            return result.Map(_ => Unit.Default);
        }
    }

    private class NestedQueryHandler(List<IMessageContext> contexts) : IQueryHandler<NestedQuery, int>
    {
        public Task<Either<Exception, int>> HandleAsync(NestedQuery query, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            contexts.Add(messageContext);
            return Task.FromResult(Either<Exception, int>.Right(1));
        }
    }
}
