using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Strategies;

namespace NEvo.Messaging.Tests.Events;

public class EventProcessingStrategySelectionTests
{
    private readonly Mock<IMessageHandlerRegistry> _registryMock = new();
    private readonly MessageContext _context = new(new Dictionary<string, string>(), new TestScopedServiceProvider([]));
    private readonly Event _event = new();
    private readonly EventProcessingOptions _options = new();

    [Theory]
    [InlineData(EventExecutionMode.Parallel, typeof(ParallelEventProcessingStrategy))]
    [InlineData(EventExecutionMode.Sequential, typeof(SequentialEventProcessingStrategy))]
    public void Factory_SelectsStrategy_ByResolvedMode(EventExecutionMode mode, Type expected)
    {
        _options.DefaultExecutionMode = mode;
        var factory = new MessageProcessingStrategyFactory([Parallel(), Sequential()], []);

        var strategy = factory.CreateForMessage(_event, _context);

        strategy.Should().BeOfType(expected);
    }

    [Fact]
    public void DefaultMode_IsSequential()
    {
        Sequential().ShouldApply(_event, _context).Should().BeTrue();
        Parallel().ShouldApply(_event, _context).Should().BeFalse();
    }

    [Fact]
    public void ResolveMode_PrefersOverride_ThenAttribute_ThenDefault()
    {
        _options.ForEvent<OverriddenEvent>(EventExecutionMode.Sequential);

        _options.ResolveMode(new AttributedEvent()).Should().Be(EventExecutionMode.Parallel);
        _options.ResolveMode(new OverriddenEvent()).Should().Be(EventExecutionMode.Sequential);
        _options.ResolveMode(new Event()).Should().Be(EventExecutionMode.Sequential);
    }

    [Fact]
    public void ResolveMode_DoesNotInheritAttribute_FromBaseEvent()
    {
        _options.ResolveMode(new DerivedFromAttributedEvent()).Should().Be(_options.DefaultExecutionMode);
    }

    [Fact]
    public async Task SequentialStrategy_StopsOnFirstFailure_WhenConfigured()
    {
        _options.StopOnFirstFailureWhenNonTransactional = true;
        var first = Handler(new Exception("first"));
        var second = Handler();
        _registryMock.Setup(r => r.GetMessageHandlers(_event)).Returns([first.Object, second.Object]);

        var result = await Sequential().ProcessMessageAsync(_event, _context, CancellationToken.None);

        result.ExpectLeft();
        second.Invocations.Should().BeEmpty();
    }

    [Fact]
    public void SequentialStrategy_DoesNotApply_ToNonEvent()
    {
        Sequential().ShouldApply(Mock.Of<IMessage>(), _context).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SequentialAndParallel_InvokeAllHandlers_AndAggregateEveryFailure(bool singleThread)
    {
        _options.DefaultExecutionMode = EventExecutionMode.Parallel;
        var first = new Exception("first");
        var second = new Exception("second");
        var handlers = new[] { Handler(first), Handler(), Handler(second), Handler() };
        _registryMock.Setup(r => r.GetMessageHandlers(_event)).Returns(handlers.Select(h => h.Object));
        IMessageProcessingStrategy strategy = singleThread ? Sequential() : Parallel();

        var result = await strategy.ProcessMessageAsync(_event, _context, CancellationToken.None);

        result.ExpectLeft().Should().BeOfType<AggregateException>()
            .Which.InnerExceptions.Should().Equal(first, second);
        foreach (var handler in handlers)
        {
            handler.Verify(h => h.HandleAsync(_event, It.IsAny<IMessageContext>(), CancellationToken.None), Times.Once);
        }
    }

    [Fact]
    public async Task SequentialStrategy_StartsNextHandler_OnlyAfterPreviousOneCompletes()
    {
        var (first, second, firstResult) = SetupBlockedFirstHandler();

        var processing = Sequential().ProcessMessageAsync(_event, _context, CancellationToken.None);

        second.Invocations.Should().BeEmpty();
        firstResult.SetResult(Either<Exception, object>.Right(Unit.Default));
        (await processing).ExpectRight();
        first.Invocations.Should().ContainSingle();
        second.Invocations.Should().ContainSingle();
    }

    [Fact]
    public async Task ParallelStrategy_StartsNextHandler_WithoutWaitingForPreviousOne()
    {
        var (_, second, firstResult) = SetupBlockedFirstHandler();

        var processing = Parallel().ProcessMessageAsync(_event, _context, CancellationToken.None);

        await WaitUntilAsync(() => second.Invocations.Count == 1);
        second.Invocations.Should().ContainSingle();
        processing.IsCompleted.Should().BeFalse();
        firstResult.SetResult(Either<Exception, object>.Right(Unit.Default));
        (await processing).ExpectRight();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5);
        }
    }

    private (Mock<IMessageHandler>, Mock<IMessageHandler>, TaskCompletionSource<Either<Exception, object>>) SetupBlockedFirstHandler()
    {
        var firstResult = new TaskCompletionSource<Either<Exception, object>>();
        var first = new Mock<IMessageHandler>();
        first.Setup(h => h.HandleAsync(_event, It.IsAny<IMessageContext>(), CancellationToken.None)).Returns(firstResult.Task);
        var second = Handler();
        _registryMock.Setup(r => r.GetMessageHandlers(_event)).Returns([first.Object, second.Object]);

        return (first, second, firstResult);
    }

    private Mock<IMessageHandler> Handler(Exception? failure = null)
    {
        var handler = new Mock<IMessageHandler>();
        handler.Setup(h => h.HandleAsync(_event, It.IsAny<IMessageContext>(), CancellationToken.None))
            .ReturnsAsync(failure is null ? Either<Exception, object>.Right(Unit.Default) : Either<Exception, object>.Left(failure));
        return handler;
    }

    private ParallelEventProcessingStrategy Parallel()
        => new(_registryMock.Object, new MessageContextAccessor(), _options);

    private SequentialEventProcessingStrategy Sequential()
        => new(_registryMock.Object, Array.Empty<MessageProcessingHandlerMiddlewareConfig>(), _options);

    private record OverriddenEvent : Event;

    [EventExecution(EventExecutionMode.Parallel)]
    private record AttributedEvent : Event;

    private record DerivedFromAttributedEvent : AttributedEvent;
}
