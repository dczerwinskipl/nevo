namespace NEvo.Messaging.Ddd.Tests;

/// <summary>AC4, AC18: what the mappings and mappers of an aggregate and of its base classes publish.</summary>
public class IntegrationEventMappingTests
{
    public record RoomMoved(int No) : Event;

    public record RoomTracked(int No) : Event;

    public record RoomNamed(string Name) : Event;

    public record Note(string Text) : Event;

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

    private sealed class RoomNotes : IIntegrationEventMapper<Room>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [new Note("mapper of Room")];
    }

    private sealed class SpecialRoomNotes : IIntegrationEventMapper<SpecialRoom>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [new Note("mapper of SpecialRoom")];
    }

    private sealed class NullMapper : IIntegrationEventMapper<Room>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [new Note("first"), null!];
    }

    private sealed class SharedMapper : IIntegrationEventMapper<Room>, IIntegrationEventMapper<SpecialRoom>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [];
    }

    private readonly RecordingPublisher _publisher = new();

    private TestHost Host(Action<IServiceCollection> register, bool defaultMapper = false) => new(setup =>
    {
        setup.DefaultMapper = defaultMapper;
        setup.Services = services =>
        {
            services.AddSingleton<IEventPublisher>(_publisher);
            register(services);
        };
    });

    [Fact]
    public async Task Dispatch_OneMappingOfAnEvent_PublishesOneResultPerEvent()
    {
        // Arrange
        await using var host = Host(services => services.AddIntegrationEventMapping<Room, Moved, RoomMoved>(e => new(e.No)));

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1), new Cancelled(9), new Moved(2)));

        // Assert
        result.IsRight.Should().BeTrue();
        _publisher.Published.Cast<RoomMoved>().Select(moved => moved.No).Should().Equal(1, 2);
    }

    [Fact]
    public async Task Dispatch_SeveralMappingsOfAnEvent_PublishesAllInTheOrderOfEventsThenRegistration()
    {
        // Arrange
        await using var host = Host(services => services
            .AddIntegrationEventMapping<Room, Moved, RoomTracked>(e => new(e.No))
            .AddIntegrationEventMapping<Room, Moved, RoomMoved>(e => new(e.No)));

        // Act
        await host.Dispatch(new Room().With(new Moved(1), new Moved(2)));

        // Assert
        _publisher.Published.Select(published => published.GetType().Name).Should()
            .Equal(nameof(RoomTracked), nameof(RoomMoved), nameof(RoomTracked), nameof(RoomMoved));
    }

    [Fact]
    public async Task Dispatch_MappingWithTheAggregate_SeesItAfterTheHandlers()
    {
        // Arrange
        var room = new Room().With(new Moved(1));
        await using var host = Host(services => services
            .AddIntegrationEventMapping<Room, Moved, RoomNamed>((aggregate, _) => new(aggregate.Name)));
        host.Script.Handle = (_, _, _, _) =>
        {
            room.Name = "after the handlers";
            return Script.Ok();
        };

        // Act
        await host.Dispatch(room);

        // Assert
        _publisher.Published.Should().ContainSingle().Which.Should().BeOfType<RoomNamed>()
            .Which.Name.Should().Be("after the handlers");
    }

    [Fact]
    public async Task Dispatch_EventsWithoutTheAggregateTheMappingNeeds_ReturnsTheErrorAndPublishesNothing()
    {
        // Arrange
        await using var host = Host(services => services
            .AddIntegrationEventMapping<Room, Moved, RoomMoved>(e => new(e.No))
            .AddIntegrationEventMapping<Room, Moved, RoomNamed>((aggregate, _) => new(aggregate.Name)));

        // Act
        var result = await host.Command((services, token) => services.Dispatcher().DispatchAsync<Room>([new Moved(1)], token));

        // Assert
        result.Error().Should().BeOfType<DomainEventConfigurationException>()
            .Which.Message.Should().ContainAll(nameof(Moved), nameof(RoomNamed), "only its events");
        _publisher.Published.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispatch_BaseAndDerivedRegistrations_AnnouncesTheBaseClassFirst(bool derivedFirst)
    {
        // Arrange
        Action<IServiceCollection> ofBase = services => services
            .AddIntegrationEventMapping<Room, Moved, Note>(e => new($"mapping of Room {e.No}"))
            .AddIntegrationEventMapper<Room, RoomNotes>();
        Action<IServiceCollection> ofDerived = services => services
            .AddIntegrationEventMapping<SpecialRoom, Cancelled, Note>(_ => new("mapping of SpecialRoom, cancelled"))
            .AddIntegrationEventMapper<SpecialRoom, SpecialRoomNotes>()
            .AddIntegrationEventMapping<SpecialRoom, Moved, RoomMoved>(e => new(e.No));
        await using var host = Host(services =>
        {
            (derivedFirst ? ofDerived : ofBase)(services);
            (derivedFirst ? ofBase : ofDerived)(services);
        });
        var room = new SpecialRoom();
        room.With(new Cancelled(1), new Moved(2));

        // Act
        await host.Dispatch(room);

        // Assert
        _publisher.Published.Select(published => published is Note note ? note.Text : published.GetType().Name).Should().Equal(
            "mapping of SpecialRoom, cancelled",
            "mapping of Room 2",
            nameof(RoomMoved),
            "mapper of Room",
            "mapper of SpecialRoom");
    }

    [Fact]
    public async Task Dispatch_BaseAggregate_IgnoresTheRegistrationsOfADerivedClass()
    {
        // Arrange
        await using var host = Host(services => services
            .AddIntegrationEventMapping<SpecialRoom, Moved, RoomMoved>(e => new(e.No))
            .AddIntegrationEventMapper<SpecialRoom, SpecialRoomNotes>());

        // Act
        await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        _publisher.Published.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_MapperNextToMappings_AnnouncesTheMappingsFirst()
    {
        // Arrange
        await using var host = Host(
            services => services.AddIntegrationEventMapping<Room, Cancelled, Note>(_ => new("mapping")),
            defaultMapper: true);
        host.Script.Map = _ => [new Note("mapper")];

        // Act
        await host.Dispatch(new Room().With(new Moved(1), new Cancelled(1)));

        // Assert
        _publisher.Notes.Should().Equal("mapping", "mapper");
    }

    [Fact]
    public async Task Dispatch_MappingThrows_ReturnsItsErrorAndPublishesNothing()
    {
        // Arrange
        var failure = new InvalidOperationException("mapping failed");
        await using var host = Host(services => services
            .AddIntegrationEventMapping<Room, Moved, RoomMoved>(e => new(e.No))
            .AddIntegrationEventMapping<Room, Cancelled, Note>(_ => throw failure));

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1), new Cancelled(1)));

        // Assert
        result.Error().Should().BeSameAs(failure);
        _publisher.Published.Should().BeEmpty();
        host.Transactions.Opened.Should().ContainSingle().Which.IsRollbackOnly.Should().BeTrue();
    }

    [Fact]
    public async Task Dispatch_MappingReturnsNull_NamesBothEventsAndPublishesNothing()
    {
        // Arrange
        await using var host = Host(services => services
            .AddIntegrationEventMapping<Room, Moved, RoomMoved>(e => new(e.No))
            .AddIntegrationEventMapping<Room, Cancelled, Note>(_ => null!));

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1), new Cancelled(1)));

        // Assert
        result.Error().Should().BeOfType<DomainEventConfigurationException>()
            .Which.Message.Should().ContainAll(nameof(Cancelled), nameof(Note));
        _publisher.Published.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_MapperReturnsNull_NamesTheMapperAndPublishesNothing()
    {
        // Arrange
        await using var host = Host(services => services
            .AddIntegrationEventMapping<Room, Moved, RoomMoved>(e => new(e.No))
            .AddIntegrationEventMapper<Room, NullMapper>());

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.Error().Should().BeOfType<DomainEventConfigurationException>()
            .Which.Message.Should().Contain(nameof(NullMapper));
        _publisher.Published.Should().BeEmpty();
    }

    public static TheoryData<string> Refused => new()
    {
        "interface aggregate",
        "no aggregate",
        "abstract event",
        "interface event",
        "interface aggregate with the aggregate form",
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void AddIntegrationEventMapping_WouldNeverRun_Throws(string registration)
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        Action add = registration switch
        {
            "interface aggregate" => () => services.AddIntegrationEventMapping<IDomainEventSource, Moved, RoomMoved>(e => new(e.No)),
            "no aggregate" => () => services.AddIntegrationEventMapping<Script, Moved, RoomMoved>(e => new(e.No)),
            "abstract event" => () => services.AddIntegrationEventMapping<Room, AbstractMoved, RoomMoved>(_ => new(1)),
            "interface event" => () => services.AddIntegrationEventMapping<Room, IDomainEvent, RoomMoved>(_ => new(1)),
            _ => () => services.AddIntegrationEventMapping<IDomainEventSource, Moved, RoomMoved>((_, e) => new(e.No)),
        };

        // Assert
        add.Should().Throw<DomainEventConfigurationException>();
        services.Should().BeEmpty();
    }

    [Theory]
    [InlineData(typeof(Room), typeof(Room))]
    [InlineData(typeof(Room), typeof(SpecialRoom))]
    [InlineData(typeof(SpecialRoom), typeof(Room))]
    public void AddIntegrationEventMapping_SameMappingAgain_NamesBothClasses(Type first, Type second)
    {
        // Arrange
        var services = new ServiceCollection();
        void Add(Type aggregate)
        {
            if (aggregate == typeof(Room))
            {
                services.AddIntegrationEventMapping<Room, Moved, RoomMoved>(e => new(e.No));
            }
            else
            {
                services.AddIntegrationEventMapping<SpecialRoom, Moved, RoomMoved>((_, e) => new(e.No));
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
    [InlineData(typeof(Room), typeof(Room))]
    [InlineData(typeof(Room), typeof(SpecialRoom))]
    [InlineData(typeof(SpecialRoom), typeof(Room))]
    public void AddIntegrationEventMapper_SameMapperAgain_NamesBothClasses(Type first, Type second)
    {
        // Arrange
        var services = new ServiceCollection();
        void Add(Type aggregate)
        {
            if (aggregate == typeof(Room))
            {
                services.AddIntegrationEventMapper<Room, SharedMapper>();
            }
            else
            {
                services.AddIntegrationEventMapper<SpecialRoom, SharedMapper>();
            }
        }

        Add(first);

        // Act
        var add = () => Add(second);

        // Assert
        add.Should().Throw<DomainEventConfigurationException>()
            .Which.Message.Should().ContainAll($"'{first.FullName}'", $"'{second.FullName}'");
    }

    [Fact]
    public void AddIntegrationEventMapping_OtherEventOrOtherAggregate_IsAllowed()
    {
        // Arrange
        var services = new ServiceCollection().AddIntegrationEventMapping<Room, Moved, RoomMoved>(e => new(e.No));

        // Act
        var add = () => services
            .AddIntegrationEventMapping<Room, Moved, RoomTracked>(e => new(e.No))
            .AddIntegrationEventMapping<Room, Cancelled, RoomMoved>(e => new(e.No))
            .AddIntegrationEventMapping<OtherAggregate, Moved, RoomMoved>(e => new(e.No));

        // Assert
        add.Should().NotThrow();
    }
}
