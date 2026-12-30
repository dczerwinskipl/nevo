namespace NEvo.Messaging.Ddd.Tests;

/// <summary>D39: the batch mappers that also see the aggregate.</summary>
public class AggregateIntegrationEventMapperTests
{
    public record Note(string Text) : Event;

    public interface ITrackedSource : IDomainEventSource;

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<Event> Published { get; } = [];

        public IEnumerable<string> Notes => Published.Cast<Note>().Select(note => note.Text);

        public Task<Either<Exception, Unit>> PublishAsync(Event @event, CancellationToken cancellationToken)
        {
            Published.Add(@event);
            return Script.Ok();
        }
    }

    private sealed class RoomState : IAggregateIntegrationEventMapper<Room>
    {
        public IEnumerable<Event> Map(Room aggregate, IReadOnlyList<IDomainEvent> raised)
            => [new Note($"{aggregate.Name} after {string.Join(",", raised.Select(e => e.GetType().Name))}")];
    }

    private sealed class RoomSummary : IAggregateIntegrationEventMapper<Room>
    {
        public IEnumerable<Event> Map(Room aggregate, IReadOnlyList<IDomainEvent> raised) => [new Note("state of Room")];
    }

    private sealed class SpecialRoomState : IAggregateIntegrationEventMapper<SpecialRoom>
    {
        public IEnumerable<Event> Map(SpecialRoom aggregate, IReadOnlyList<IDomainEvent> raised) => [new Note("state of SpecialRoom")];
    }

    private sealed class RoomEvents : IIntegrationEventMapper<Room>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [new Note("events of Room")];
    }

    private sealed class SpecialRoomEvents : IIntegrationEventMapper<SpecialRoom>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [new Note("events of SpecialRoom")];
    }

    private sealed class NullState : IAggregateIntegrationEventMapper<Room>
    {
        public IEnumerable<Event> Map(Room aggregate, IReadOnlyList<IDomainEvent> raised) => [new Note("first"), null!];
    }

    private sealed class FailingState : IAggregateIntegrationEventMapper<Room>
    {
        public static readonly InvalidOperationException Failure = new("mapper failed");

        public IEnumerable<Event> Map(Room aggregate, IReadOnlyList<IDomainEvent> raised) => throw Failure;
    }

    private sealed class BothForms : IIntegrationEventMapper<Room>, IAggregateIntegrationEventMapper<Room>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [];

        public IEnumerable<Event> Map(Room aggregate, IReadOnlyList<IDomainEvent> raised) => [];
    }

    private sealed class AnySource : IAggregateIntegrationEventMapper<IDomainEventSource>
    {
        public IEnumerable<Event> Map(IDomainEventSource aggregate, IReadOnlyList<IDomainEvent> raised) => [];
    }

    private readonly RecordingPublisher _publisher = new();

    private TestHost Host(Action<IServiceCollection> register) => new(setup =>
    {
        setup.DefaultMapper = false;
        setup.Services = services =>
        {
            services.AddSingleton<IEventPublisher>(_publisher);
            register(services);
        };
    });

    [Fact]
    public async Task Dispatch_AggregateMapper_SeesTheAggregateAfterTheHandlersAndAllEvents()
    {
        // Arrange
        var room = new Room().With(new Moved(1), new Cancelled(2));
        await using var host = Host(services => services.AddAggregateIntegrationEventMapper<Room, RoomState>());
        host.Script.Handle = (_, _, _, _) =>
        {
            room.Name = "handled";
            return Script.Ok();
        };

        // Act
        var result = await host.Dispatch(room);

        // Assert
        result.IsRight.Should().BeTrue();
        _publisher.Notes.Should().Equal("handled after Moved,Cancelled");
    }

    [Fact]
    public async Task Dispatch_SeveralMappers_PublishesMappingsThenMappersInTheOrderOfRegistration()
    {
        // Arrange
        await using var host = Host(services => services
            .AddAggregateIntegrationEventMapper<Room, RoomSummary>()
            .AddIntegrationEventMapper<Room, RoomEvents>()
            .AddAggregateIntegrationEventMapper<Room, RoomState>()
            .AddIntegrationEventMapping<Room, Moved, Note>(_ => new("mapping")));

        // Act
        await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        _publisher.Notes.Should().Equal("mapping", "state of Room", "events of Room", " after Moved");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispatch_BaseAndDerivedMappers_AnnouncesTheBaseClassFirst(bool derivedFirst)
    {
        // Arrange
        Action<IServiceCollection> ofBase = services => services
            .AddAggregateIntegrationEventMapper<Room, RoomSummary>()
            .AddIntegrationEventMapper<Room, RoomEvents>();
        Action<IServiceCollection> ofDerived = services => services
            .AddIntegrationEventMapper<SpecialRoom, SpecialRoomEvents>()
            .AddAggregateIntegrationEventMapper<SpecialRoom, SpecialRoomState>()
            .AddIntegrationEventMapping<SpecialRoom, Moved, Note>(_ => new("mapping of SpecialRoom"));
        await using var host = Host(services =>
        {
            (derivedFirst ? ofDerived : ofBase)(services);
            (derivedFirst ? ofBase : ofDerived)(services);
        });
        var room = new SpecialRoom();
        room.With(new Moved(1));

        // Act
        await host.Dispatch(room);

        // Assert
        _publisher.Notes.Should().Equal(
            "mapping of SpecialRoom",
            "state of Room",
            "events of Room",
            "events of SpecialRoom",
            "state of SpecialRoom");
    }

    [Fact]
    public async Task Dispatch_BaseAggregate_IgnoresTheMapperOfADerivedClass()
    {
        // Arrange
        await using var host = Host(services => services.AddAggregateIntegrationEventMapper<SpecialRoom, SpecialRoomState>());

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.IsRight.Should().BeTrue();
        _publisher.Published.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_EventsWithoutTheAggregateTheMapperNeeds_ReturnsTheErrorAndRollsBack()
    {
        // Arrange
        await using var host = Host(services => services
            .AddIntegrationEventMapping<Room, Moved, Note>(_ => new("mapping"))
            .AddAggregateIntegrationEventMapper<Room, RoomState>());

        // Act
        var result = await host.Command((services, token) => services.Dispatcher().DispatchAsync<Room>([new Moved(1)], token));

        // Assert
        result.Error().Should().BeOfType<DomainEventConfigurationException>()
            .Which.Message.Should().ContainAll(nameof(RoomState), "only its events");
        _publisher.Published.Should().BeEmpty();
        host.Transactions.Opened.Should().ContainSingle().Which.IsRollbackOnly.Should().BeTrue();
    }

    [Fact]
    public async Task Dispatch_AggregateMapperReturnsNull_NamesTheMapperAndPublishesNothing()
    {
        // Arrange
        await using var host = Host(services => services.AddAggregateIntegrationEventMapper<Room, NullState>());

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.Error().Should().BeOfType<DomainEventConfigurationException>()
            .Which.Message.Should().Contain(nameof(NullState));
        _publisher.Published.Should().BeEmpty();
        host.Transactions.Opened.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task Dispatch_AggregateMapperThrows_ReturnsItsErrorAndRollsBack()
    {
        // Arrange
        await using var host = Host(services => services.AddAggregateIntegrationEventMapper<Room, FailingState>());

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.Error().Should().BeSameAs(FailingState.Failure);
        _publisher.Published.Should().BeEmpty();
        host.Transactions.Opened.Should().ContainSingle().Which.IsRollbackOnly.Should().BeTrue();
    }

    [Theory]
    [InlineData(typeof(Room), typeof(Room))]
    [InlineData(typeof(Room), typeof(SpecialRoom))]
    [InlineData(typeof(SpecialRoom), typeof(Room))]
    public void AddAggregateIntegrationEventMapper_SameMapperAgain_NamesBothClasses(Type first, Type second)
    {
        // Arrange
        var services = new ServiceCollection();
        void Add(Type aggregate)
        {
            if (aggregate == typeof(Room))
            {
                services.AddAggregateIntegrationEventMapper<Room, RoomState>();
            }
            else
            {
                // The interface is contravariant: the mapper of Room serves SpecialRoom too.
                services.AddAggregateIntegrationEventMapper<SpecialRoom, RoomState>();
            }
        }

        Add(first);

        // Act
        var add = () => Add(second);

        // Assert
        add.Should().Throw<DomainEventConfigurationException>()
            .Which.Message.Should().ContainAll($"'{first.FullName}'", $"'{second.FullName}'");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddAggregateIntegrationEventMapper_ClassRegisteredAsBothKinds_Throws(bool aggregateFormFirst)
    {
        // Arrange
        var services = new ServiceCollection();
        Action events = () => services.AddIntegrationEventMapper<Room, BothForms>();
        Action state = () => services.AddAggregateIntegrationEventMapper<Room, BothForms>();
        (aggregateFormFirst ? state : events)();

        // Act
        var add = aggregateFormFirst ? events : state;

        // Assert
        add.Should().Throw<DomainEventConfigurationException>().Which.Message.Should().Contain(nameof(BothForms));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddAggregateIntegrationEventMapper_InterfaceAggregate_Throws(bool derivedInterface)
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        Action add = derivedInterface
            ? () => services.AddAggregateIntegrationEventMapper<ITrackedSource, AnySource>()
            : () => services.AddAggregateIntegrationEventMapper<IDomainEventSource, AnySource>();

        // Assert
        add.Should().Throw<DomainEventConfigurationException>();
        services.Should().BeEmpty();
    }
}
