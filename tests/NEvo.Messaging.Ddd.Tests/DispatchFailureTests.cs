namespace NEvo.Messaging.Ddd.Tests;

/// <summary>AC15: what a failed dispatch returns and does to the transaction.</summary>
public class DispatchFailureTests
{
    private static readonly Type[] FiveHandlers =
        [typeof(First), typeof(Second), typeof(Third), typeof(Fourth), typeof(Fifth), typeof(OnAnnounced)];

    [Fact]
    public async Task Dispatch_ThirdOfFiveHandlersFails_RunsNothingAfterIt()
    {
        // Arrange
        var error = new InvalidOperationException("third");
        await using var host = new TestHost(s => s.Handlers = FiveHandlers);
        host.Script.Handle = (name, _, _, _) => name == "third" ? Script.Fail(error) : Script.Ok();

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1), new Moved(2)));

        // Assert
        result.Error().Should().BeSameAs(error);
        host.Script.Calls.Should().Equal("first:Moved1", "second:Moved1", "third:Moved1");
        host.Script.Mapped.Should().BeEmpty();
        host.Transactions.Opened.Single().State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Theory]
    [InlineData("handler")]
    [InlineData("throwing handler")]
    [InlineData("mapper")]
    [InlineData("publisher")]
    public async Task Command_IgnoresFailedDispatch_EndsWithTransactionAborted(string source)
    {
        // Arrange
        var error = new InvalidOperationException(source);
        var publisher = new Mock<IEventPublisher>();
        publisher.Setup(p => p.PublishAsync(It.IsAny<Event>(), It.IsAny<CancellationToken>())).ReturnsAsync(Either<Exception, Unit>.Left(error));
        await using var host = new TestHost(s =>
        {
            if (source == "publisher")
            {
                s.Services = services => services.AddScoped(_ => publisher.Object);
            }
        });
        host.Script.Handle = (_, _, _, _) => source switch
        {
            "handler" => Script.Fail(error),
            "throwing handler" => throw error,
            _ => Script.Ok(),
        };
        if (source == "mapper")
        {
            host.Script.Map = _ => throw error;
        }

        Either<Exception, Unit>? dispatched = null;

        // Act
        var result = await host.Command(async (services, token) =>
        {
            dispatched = await services.Dispatcher().DispatchAsync(new Room().With(new Moved(1)), token);
            return Unit.Default;
        });

        // Assert
        dispatched!.Value.Error().Should().BeSameAs(error);
        result.Error().Should().BeOfType<TransactionAbortedException>().Which.InnerException.Should().BeSameAs(error);
        host.Transactions.Opened.Single().State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task Dispatch_HandlerRefuses_ReturnsTheRefusalUnwrapped()
    {
        // Arrange
        var refusal = new Refusal("room.taken", "The room is taken.").ToException();
        await using var host = new TestHost();
        host.Script.Handle = (_, _, _, _) => Script.Fail(refusal);

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.Error().Should().BeSameAs(refusal);
        refusal.Should().BeOfType<MessageRefusedException>().Which.Code.Should().Be("room.taken");
        refusal.Message.Should().Be("The room is taken.");
    }

    [Fact]
    public async Task Dispatch_InProcessIntegrationHandlerFails_KeepsTheAggregateException()
    {
        // Arrange
        var refusal = new MessageRefusedException("other.module", "no");
        await using var host = new TestHost();
        host.Script.Integration = (_, _) => Script.Fail(refusal);

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.Error().Should().BeOfType<AggregateException>().Which.InnerExceptions.Should().Equal(refusal);
        host.Transactions.Opened.Single().State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Theory]
    [InlineData(32, true)]
    [InlineData(33, false)]
    public async Task Dispatch_EventsKeepCausingEvents_StopsAfterThirtyTwoRounds(int rounds, bool succeeds)
    {
        // Arrange
        await using var host = new TestHost();
        var room = new Room().With(new Moved(1));
        host.Script.Handle = (name, domainEvent, _, _) =>
        {
            if (name == "first" && domainEvent is Moved moved && moved.No < rounds)
            {
                room.With(new Moved(moved.No + 1));
            }

            return Script.Ok();
        };

        // Act
        var result = await host.Dispatch(room);

        // Assert
        result.IsRight.Should().Be(succeeds);
        if (!succeeds)
        {
            result.Error().Should().BeOfType<InvalidOperationException>();
            host.Script.Mapped.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Dispatch_WithoutTransaction_IsAnErrorUnlessTheHostAllowsIt(bool required)
    {
        // Arrange
        await using var host = new TestHost(s => s.Options = o =>
        {
            o.RequireTransaction = required;
            o.RequireUndispatchedEventCheck = false;
        });
        var room = new Room().With(new Moved(1));

        // Act
        var result = await host.Dispatch(room, transaction: false);

        // Assert
        result.IsRight.Should().Be(!required);
        if (required)
        {
            result.Error().Should().BeOfType<DomainEventConfigurationException>();
            room.DomainEvents.Should().ContainSingle();
            host.Script.Calls.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Dispatch_EventDerivingFromEvent_IsRefused()
    {
        // Arrange
        await using var host = new TestHost();

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1), new LegacyMoved()));

        // Assert
        result.Error().Should().BeOfType<DomainEventConfigurationException>().Which.Message.Should().Contain(nameof(LegacyMoved));
        host.Script.Calls.Should().BeEmpty();
        host.Transactions.Opened.Single().State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task Dispatch_CancelledWhileHandling_HandlesNoFurtherEventAndRollsBack()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await using var host = new TestHost();
        var tokens = new List<CancellationToken>();
        host.Script.Handle = (_, _, _, token) =>
        {
            tokens.Add(token);
            cancellation.Cancel();
            return Script.Ok();
        };
        Either<Exception, Unit>? dispatched = null;

        // Act
        await host.Command(
            async (services, token) =>
            {
                dispatched = await services.Dispatcher().DispatchAsync(new Room().With(new Moved(1), new Moved(2)), token);
                return Unit.Default;
            },
            cancellationToken: cancellation.Token);

        // Assert
        dispatched!.Value.Error().Should().BeAssignableTo<OperationCanceledException>();
        host.Script.Calls.Should().Equal("first:Moved1", "second:Moved1");
        tokens.Should().OnlyContain(token => token == cancellation.Token);
        host.Transactions.Opened.Single().State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task Dispatch_Publishes_PassesTheTokenToThePublisher()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var publisher = new Mock<IEventPublisher>();
        publisher.Setup(p => p.PublishAsync(It.IsAny<Event>(), cancellation.Token))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        await using var host = new TestHost(s => s.Services = services => services.AddScoped(_ => publisher.Object));

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)), cancellationToken: cancellation.Token);

        // Assert
        result.IsRight.Should().BeTrue();
        publisher.Verify(p => p.PublishAsync(It.IsAny<Event>(), cancellation.Token), Times.Once);
    }
}
