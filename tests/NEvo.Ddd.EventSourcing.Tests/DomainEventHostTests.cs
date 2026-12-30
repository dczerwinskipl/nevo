using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Outbox;

namespace NEvo.Ddd.EventSourcing.Tests;

// Event sourcing on the real dispatcher, in a Generic Host without transactions.
public class DomainEventHostTests
{
    private sealed record DocumentWasRevised(int Changes) : Event;
    private sealed record DocumentWasApproved(Guid DocumentId) : Event;
    private sealed record DocumentWasSealed(Guid DocumentId) : Event;

    // Created stays private, all changes of one dispatch become one event, an approval becomes two.
    private sealed class DocumentMapper : IIntegrationEventMapper<Document>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
        {
            var changes = raised.OfType<DocumentChanged>().Count();
            if (changes > 0)
            {
                yield return new DocumentWasRevised(changes);
            }

            foreach (var approved in raised.OfType<DocumentApproved>())
            {
                yield return new DocumentWasApproved(approved.DocumentId);
                yield return new DocumentWasSealed(approved.DocumentId);
            }
        }
    }

    private sealed class Handled
    {
        public List<IDomainEvent> Events { get; } = [];
        public Exception? Failure { get; set; }
    }

    private sealed class CreatedHandler(Handled handled) : IDomainEventHandler<DocumentCreated>
    {
        public Task<Either<Exception, Unit>> HandleAsync(DocumentCreated domainEvent, IMessageContext context, CancellationToken cancellationToken)
        {
            handled.Events.Add(domainEvent);
            return Task.FromResult(handled.Failure is { } failure
                ? Either<Exception, Unit>.Left(failure)
                : Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<Event> Published { get; } = [];

        public Task<Either<Exception, Unit>> PublishAsync(Event @event, CancellationToken cancellationToken)
        {
            Published.Add(@event);
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    private readonly Handled _handled = new();
    private readonly RecordingPublisher _publisher = new();

    private IHost BuildHost(Action<IServiceCollection>? configure = null, params Type[] aggregateTypes)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(_handled);
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddEventSourcing(aggregateTypes.Length == 0 ? [typeof(Document)] : aggregateTypes);
        builder.Services.AddSingleton<IEventPublisher>(_publisher);
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(CreatedHandler)));
        configure?.Invoke(builder.Services);
        return builder.Build();
    }

    private static async Task<Either<Exception, Unit>> Send(IHost host, Command command)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
    }

    [Theory]
    [InlineData(typeof(MisconfiguredAggregate), nameof(MessageDeciderOutput))]
    [InlineData(typeof(ApplyOnlyMisconfiguredAggregate), nameof(MessageAppliedEvent))]
    public async Task Start_AggregateUsesAnEventDerivedEvent_Throws(Type aggregateType, string eventName)
    {
        // arrange
        using var host = BuildHost(aggregateTypes: aggregateType);

        // act
        var start = () => host.StartAsync();

        // assert
        (await start.Should().ThrowAsync<DomainEventConfigurationException>())
            .Which.Message.Should().Contain(eventName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_SeveralAggregatesUseOldEvents_ReportsAllOfThem(bool domainEventsRegisteredFirst)
    {
        // arrange
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        if (domainEventsRegisteredFirst)
        {
            builder.Services.AddDomainEvents(o => o.RequireUndispatchedEventCheck = false);
        }

        builder.Services.AddEventSourcing(typeof(MisconfiguredAggregate), typeof(ApplyOnlyMisconfiguredAggregate));
        using var host = builder.Build();

        // act
        var start = () => host.StartAsync();

        // assert
        (await start.Should().ThrowAsync<DomainEventConfigurationException>())
            .Which.Message.Should().ContainAll(nameof(MessageDeciderOutput), nameof(MessageAppliedEvent));
    }

    [Fact]
    public async Task Start_OutboxRouteForAnAggregateEvent_Throws()
    {
        // arrange
        using var host = BuildHost(services => services.Configure<OutboxDeliveryOptions>(o => o.Route(typeof(DocumentCreated), "elsewhere")));

        // act
        var start = () => host.StartAsync();

        // assert
        (await start.Should().ThrowAsync<DomainEventConfigurationException>())
            .Which.Message.Should().Contain("outbox has a route");
    }

    [Fact]
    public async Task Send_EventSourcingOnlyHost_HandlesTheEventWithoutTransactionOrCheck()
    {
        // arrange
        using var host = BuildHost();
        await host.StartAsync();
        var id = Guid.NewGuid();

        // act
        var result = await Send(host, new CreateDocument(id, "Data"));

        // assert
        result.Should().BeRight();
        _handled.Events.Should().ContainSingle().Which.Should().Be(new DocumentCreated(id, "Data"));
        _publisher.Published.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_WithDomainEventsAndNoCheck_Throws()
    {
        // arrange
        using var host = BuildHost(services => services.AddDomainEvents());

        // act
        var start = () => host.StartAsync();

        // assert
        (await start.Should().ThrowAsync<DomainEventConfigurationException>())
            .Which.Message.Should().Contain("AddDomainEventCheck");
    }

    [Fact]
    public async Task Send_WithDomainEventsAndCheckNotRequired_Succeeds()
    {
        // arrange
        using var host = BuildHost(services => services.AddDomainEvents(o => o.RequireUndispatchedEventCheck = false));
        await host.StartAsync();

        // act
        var result = await Send(host, new CreateDocument(Guid.NewGuid(), "Data"));

        // assert
        result.Should().BeRight();
        _handled.Events.Should().ContainSingle();
    }

    [Fact]
    public async Task Send_DomainEventHandlerFails_ReturnsItsErrorAndTheEventStaysStored()
    {
        // arrange
        using var host = BuildHost();
        await host.StartAsync();
        var failure = new InvalidOperationException("handler failed");
        _handled.Failure = failure;
        var id = Guid.NewGuid();

        // act
        var result = await Send(host, new CreateDocument(id, "Data"));

        // assert
        result.Should().BeLeft().Which.Should().BeSameAs(failure);
        await using var scope = host.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<IAggregateRepository>()
            .LoadAggregateAsync<Document, Guid>(id, CancellationToken.None);
        stored.Should().BeRight().Which.Should().BeSome();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DispatchAsync_DerivedDocumentState_UsesTheDocumentMapperForNoneOneAndSeveralEvents(bool approvedState)
    {
        // arrange
        using var host = BuildHost(services => services.AddIntegrationEventMapper<Document, DocumentMapper>());
        await host.StartAsync();
        var id = Guid.NewGuid();
        await using var scope = host.Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>();
        Task<Either<Exception, Unit>> Dispatch(params IDomainEvent[] events) => approvedState
            ? dispatcher.DispatchAsync<ApprovedDocument>(events, CancellationToken.None)
            : dispatcher.DispatchAsync<EditableDocument>(events, CancellationToken.None);

        // act
        var unmapped = await Dispatch(new DocumentCreated(id, "Data"));
        var publishedAfterUnmapped = _publisher.Published.Count;
        var manyToOne = await Dispatch(new DocumentChanged(id, "A"), new DocumentChanged(id, "B"));
        var oneToMany = await Dispatch(new DocumentApproved(id));

        // assert
        unmapped.Should().BeRight();
        manyToOne.Should().BeRight();
        oneToMany.Should().BeRight();
        publishedAfterUnmapped.Should().Be(0);
        _publisher.Published.Select(published => published.GetType()).Should()
            .Equal(typeof(DocumentWasRevised), typeof(DocumentWasApproved), typeof(DocumentWasSealed));
        _publisher.Published.OfType<DocumentWasRevised>().Single().Changes.Should().Be(2);
    }
}
