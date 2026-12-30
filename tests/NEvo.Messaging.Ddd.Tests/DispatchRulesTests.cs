namespace NEvo.Messaging.Ddd.Tests;

/// <summary>AC15: the rules I1 to I8 of a dispatch.</summary>
public class DispatchRulesTests
{
    [Fact]
    public async Task Dispatch_TwoEvents_HandlesEachByAllHandlersBeforeTheNext()
    {
        // Arrange
        await using var host = new TestHost();

        // Act
        await host.Dispatch(new Room().With(new Moved(1), new Moved(2)));

        // Assert
        host.Script.Calls.Should().Equal(
            "first:Moved1", "second:Moved1", "first:Moved2", "second:Moved2", "integration:Moved,Moved");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispatch_HandlerRuns_EventsHaveLeftTheAggregateForGood(bool fails)
    {
        // Arrange
        await using var host = new TestHost();
        var room = new Room().With(new Moved(1), new Moved(2));
        var waiting = new List<int>();
        host.Script.Handle = (_, _, _, _) =>
        {
            waiting.Add(room.DomainEvents.Count);
            return fails ? Script.Fail(new InvalidOperationException()) : Script.Ok();
        };

        // Act
        await host.Dispatch(room);

        // Assert
        waiting.Should().NotBeEmpty().And.OnlyContain(count => count == 0);
        room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_HandlerRaisesOnTheSameAggregate_JoinsTheDispatchAndMapsOnce()
    {
        // Arrange
        await using var host = new TestHost();
        var room = new Room().With(new Moved(1));
        host.Script.Handle = (name, domainEvent, _, _) =>
        {
            if (name == "first" && domainEvent is Moved)
            {
                room.With(new Cancelled(2));
            }

            return Script.Ok();
        };

        // Act
        var result = await host.Dispatch(room);

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Calls.Should().Equal("first:Moved1", "second:Moved1", "cancelled:Cancelled2", "integration:Moved,Cancelled");
        host.Script.Mapped.Should().ContainSingle();
    }

    [Fact]
    public async Task Dispatch_HandlerDispatchesTheSameAggregate_ReturnsAtOnceAndTheOuterDispatchHandles()
    {
        // Arrange
        await using var host = new TestHost();
        var room = new Room().With(new Moved(1));
        var callsAtReturn = 0;
        host.Script.Handle = async (name, domainEvent, services, token) =>
        {
            if (name != "first")
            {
                return Unit.Default;
            }

            room.With(new Cancelled(2));
            var inner = await services.Dispatcher().DispatchAsync(room, token);
            callsAtReturn = host.Script.Calls.Count;
            return inner;
        };

        // Act
        var result = await host.Dispatch(room);

        // Assert
        result.IsRight.Should().BeTrue();
        callsAtReturn.Should().Be(1);
        host.Script.Calls.Should().Equal("first:Moved1", "second:Moved1", "cancelled:Cancelled2", "integration:Moved,Cancelled");
        host.Script.Mapped.Should().ContainSingle();
    }

    [Fact]
    public async Task Dispatch_IntegrationHandlerDispatchesTheSameAggregate_StartsAGroupOfItsOwn()
    {
        // Arrange
        await using var host = new TestHost();
        var room = new Room().With(new Moved(1));
        host.Script.Integration = async (message, services) =>
        {
            if (message.Text != "Moved")
            {
                return Unit.Default;
            }

            room.With(new Cancelled(2));
            return await services.Dispatcher().DispatchAsync(room, CancellationToken.None);
        };

        // Act
        var result = await host.Dispatch(room);

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Calls.Should().Equal(
            "first:Moved1", "second:Moved1", "integration:Moved", "cancelled:Cancelled2", "integration:Cancelled");
        host.Script.Mapped.Should().HaveCount(2);
        host.Transactions.Opened.Should().ContainSingle();
        room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_HandlerChangesAnotherAggregate_LeavesItsEventsUntilItIsDispatched()
    {
        // Arrange
        await using var host = new TestHost();
        var dispatched = new Room(2);
        var forgotten = new Room(3);
        host.Script.Handle = async (name, domainEvent, services, token) =>
        {
            if (name != "first")
            {
                return Unit.Default;
            }

            dispatched.With(new Cancelled(2));
            forgotten.With(new Cancelled(3));
            return await services.Dispatcher().DispatchAsync(dispatched, token);
        };

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Calls.Should().Equal(
            "first:Moved1", "cancelled:Cancelled2", "integration:Cancelled", "second:Moved1", "integration:Moved");
        forgotten.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public async Task Dispatch_SameAggregateAgain_DoesNothingUntilThereAreNewEvents()
    {
        // Arrange
        await using var host = new TestHost();
        var room = new Room().With(new Moved(1));

        // Act
        var result = await host.Command(async (services, token) =>
        {
            await services.Dispatcher().DispatchAsync(room, token);
            var again = await services.Dispatcher().DispatchAsync(room, token);
            room.With(new Cancelled(2));
            await services.Dispatcher().DispatchAsync(room, token);
            return again;
        });

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Calls.Should().Equal(
            "first:Moved1", "second:Moved1", "integration:Moved", "cancelled:Cancelled2", "integration:Cancelled");
    }

    [Fact]
    public async Task Dispatch_HandlerOfDomainEvent_WorksInTheScopeAndTransactionOfTheCommand()
    {
        // Arrange
        await using var host = new TestHost();
        var seen = new List<(ITransactionContext, Guid?)>();
        host.Script.Handle = (_, _, services, _) =>
        {
            var context = services.GetRequiredService<ITransactionContext>();
            seen.Add((context, context.CurrentTransaction?.TransactionId));
            return Script.Ok();
        };
        ITransactionContext? ofCommand = null;

        // Act
        await host.Command((services, token) =>
        {
            ofCommand = services.GetRequiredService<ITransactionContext>();
            return services.Dispatcher().DispatchAsync(new Room().With(new Moved(1)), token);
        });

        // Assert
        var transaction = host.Transactions.Opened.Should().ContainSingle().Subject;
        seen.Should().HaveCount(2).And.OnlyContain(item => ReferenceEquals(item.Item1, ofCommand) && item.Item2 == transaction.TransactionId);
    }

    [Fact]
    public async Task Dispatch_EventWithoutHandlerOrMapper_Succeeds()
    {
        // Arrange
        await using var host = new TestHost();

        // Act
        var result = await host.Command((services, token) =>
            services.Dispatcher().DispatchAsync<OtherAggregate>([new Unheard()], token));

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Calls.Should().BeEmpty();
    }
}
