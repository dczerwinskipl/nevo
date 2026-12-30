namespace NEvo.Messaging.Ddd.Tests;

/// <summary>AC4: what the mapper of an aggregate decides to publish.</summary>
public class IntegrationEventMapperTests
{
    public static TheoryData<int, string[], string[]> Mappings => new()
    {
        { 1, [], [] },
        { 1, ["only"], ["only"] },
        { 2, ["both"], ["both"] },
        { 1, ["one", "two"], ["one", "two"] },
    };

    [Theory]
    [MemberData(nameof(Mappings))]
    public async Task Dispatch_MapperReturnsEvents_PublishesThemInOrder(int raised, string[] mapped, string[] published)
    {
        // Arrange
        await using var host = new TestHost(s => s.Handlers = [typeof(OnAnnounced)]);
        host.Script.Map = _ => mapped.Select(text => new Announced(text));
        var room = new Room().With(Enumerable.Range(1, raised).Select(no => (IDomainEvent)new Moved(no)).ToArray());

        // Act
        var result = await host.Dispatch(room);

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Mapped.Should().ContainSingle().Which.Should().HaveCount(raised);
        host.Script.Calls.Should().Equal(published.Select(text => $"integration:{text}"));
    }

    [Theory]
    [InlineData(1, "Moved,Cancelled")]
    [InlineData(2, "Moved;Cancelled")]
    public async Task Dispatch_OneOrTwoCalls_GivesTheMapperTheEventsOfEachCall(int dispatches, string expected)
    {
        // Arrange
        await using var host = new TestHost(s => s.Handlers = [typeof(OnAnnounced)]);
        var room = new Room();

        // Act
        await host.Command(async (services, token) =>
        {
            room.With(new Moved(1));
            if (dispatches == 2)
            {
                await services.Dispatcher().DispatchAsync(room, token);
            }

            room.With(new Cancelled(1));
            return await services.Dispatcher().DispatchAsync(room, token);
        });

        // Assert
        host.Script.Calls.Should().Equal(expected.Split(';').Select(text => $"integration:{text}"));
    }

    [Theory]
    [InlineData(false, "Moved")]
    [InlineData(true, "Moved;special")]
    public async Task Dispatch_DerivedAggregate_UsesTheMapperOfItsBaseAndItsOwn(bool own, string published)
    {
        // Arrange
        await using var host = new TestHost(s =>
        {
            if (own)
            {
                s.Services = services => services.AddIntegrationEventMapper<SpecialRoom, SpecialRoomMapper>();
            }
        });
        var room = new SpecialRoom();
        room.With(new Moved(1));

        // Act
        await host.Dispatch(room);

        // Assert
        host.Script.Calls.Where(call => call.StartsWith("integration:", StringComparison.Ordinal)).Should()
            .Equal(published.Split(';').Select(text => $"integration:{text}"));
    }

    [Fact]
    public async Task Dispatch_EventsOfAnAggregateThatReturnsThem_HandlesAndMapsThemWithoutTransaction()
    {
        // Arrange
        await using var host = new TestHost();

        // Act
        var result = await host.Command(
            (services, token) => services.Dispatcher().DispatchAsync<SpecialRoom>([new Moved(1)], token),
            transaction: false);

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Calls.Should().Equal("first:Moved1", "second:Moved1", "integration:Moved");
    }

    [Fact]
    public void AddIntegrationEventMapper_Interface_Throws()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var add = () => services.AddIntegrationEventMapper<IAggregateRoot<int>, InterfaceMapper>();

        // Assert
        add.Should().Throw<DomainEventConfigurationException>();
    }

    [Fact]
    public void AddIntegrationEventMapper_ClassThatIsNoAggregate_Throws()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var add = () => services.AddIntegrationEventMapper<Script, ScriptMapper>();

        // Assert
        add.Should().Throw<DomainEventConfigurationException>();
    }

    [Fact]
    public void AddIntegrationEventMapper_SecondForTheSameAggregate_Throws()
    {
        // Arrange
        var services = new ServiceCollection().AddIntegrationEventMapper<Room, RoomMapper>();

        // Act
        var add = () => services.AddIntegrationEventMapper<Room, RoomMapper>();

        // Assert
        add.Should().Throw<DomainEventConfigurationException>();
    }

    [Fact]
    public void AddIntegrationEventMapper_AggregateRootWithoutEventSource_RegistersTheMapperScoped()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddIntegrationEventMapper<OtherAggregate, OtherMapper>();

        // Assert
        services.Should().ContainSingle(d => d.ServiceType == typeof(OtherMapper)).Which.Lifetime.Should().Be(ServiceLifetime.Scoped);
    }

    private sealed class InterfaceMapper : IIntegrationEventMapper<IAggregateRoot<int>>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [];
    }

    private sealed class ScriptMapper : IIntegrationEventMapper<Script>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [];
    }
}
