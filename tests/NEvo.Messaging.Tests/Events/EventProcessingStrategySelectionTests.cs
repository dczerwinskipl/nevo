using LanguageExt;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Strategies;

namespace NEvo.Messaging.Tests.Events;

// CURRENT BEHAVIOR: strategy selection is driven by ThreadingOptions.SingleThread.
// A Task that replaces ForceSingleThread() with an explicit policy is expected to update these tests.
public class EventProcessingStrategySelectionTests
{
    private readonly Mock<IMessageHandlerRegistry> _registryMock = new();
    private readonly MessageContext _context = new(new Dictionary<string, string>(), Mock.Of<IServiceProvider>());
    private readonly Event _event = new();

    [Theory]
    [InlineData(false, typeof(ParallelEventProcessingStrategy))]
    [InlineData(true, typeof(SequentialEventProcessingStrategy))]
    public void Factory_SelectsStrategy_ByThreadingOptions(bool singleThread, Type expected)
    {
        if (singleThread)
        {
            _context.GetThreadingOptions().ForceSingleThread();
        }
        var factory = new MessageProcessingStrategyFactory([Parallel(), Sequential()], []);

        var strategy = factory.CreateForMessage(_event, _context);

        strategy.Should().BeOfType(expected);
    }

    [Fact]
    public void SequentialStrategy_DoesNotApply_ToNonEvent_EvenWhenSingleThreadIsForced()
    {
        _context.GetThreadingOptions().ForceSingleThread();

        Sequential().ShouldApply(Mock.Of<IMessage>(), _context).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessMessageAsync_InvokesAllHandlers_AndAggregatesEveryFailure(bool singleThread)
    {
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
            handler.Verify(h => h.HandleAsync(_event, _context, CancellationToken.None), Times.Once);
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

        second.Invocations.Should().ContainSingle();
        processing.IsCompleted.Should().BeFalse();
        firstResult.SetResult(Either<Exception, object>.Right(Unit.Default));
        (await processing).ExpectRight();
    }

    private (Mock<IMessageHandler>, Mock<IMessageHandler>, TaskCompletionSource<Either<Exception, object>>) SetupBlockedFirstHandler()
    {
        var firstResult = new TaskCompletionSource<Either<Exception, object>>();
        var first = new Mock<IMessageHandler>();
        first.Setup(h => h.HandleAsync(_event, _context, CancellationToken.None)).Returns(firstResult.Task);
        var second = Handler();
        _registryMock.Setup(r => r.GetMessageHandlers(_event)).Returns([first.Object, second.Object]);

        return (first, second, firstResult);
    }

    private Mock<IMessageHandler> Handler(Exception? failure = null)
    {
        var handler = new Mock<IMessageHandler>();
        handler.Setup(h => h.HandleAsync(_event, _context, CancellationToken.None))
            .ReturnsAsync(failure is null ? Either<Exception, object>.Right(Unit.Default) : Either<Exception, object>.Left(failure));
        return handler;
    }

    private ParallelEventProcessingStrategy Parallel()
        => new(_registryMock.Object, Array.Empty<MessageProcessingHandlerMiddlewareConfig>());

    private SequentialEventProcessingStrategy Sequential()
        => new(_registryMock.Object, Array.Empty<MessageProcessingHandlerMiddlewareConfig>());
}
