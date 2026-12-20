using LanguageExt;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Messaging.Tests.Handling.Middleware;

public class InboxMessageProcessingMiddlewareTests
{
    public record SampleEvent : Event;
    public record SampleQuery : Message<int>;

    private readonly Mock<IMessage> _messageMock = new();
    private readonly Mock<IMessageHandler> _handlerMock = new();
    private readonly Mock<IMessageContext> _contextMock = new();
    private readonly Mock<IMessageInbox> _inboxMock = new();
    private readonly Mock<Func<Task<Either<Exception, object>>>> _nextMock = new();
    private readonly InboxOptions _options = new();
    private readonly EventProcessingOptions _eventOptions = new();

    public InboxMessageProcessingMiddlewareTests()
    {
        _nextMock.Setup(n => n.Invoke()).ReturnsAsync(Either<Exception, object>.Right(new object()));
        SetupInbox(processed: false);
    }

    private void SetupInbox(bool processed)
    {
        _inboxMock.Setup(m => m.IsAlreadyProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, bool>.Right(processed));
        _inboxMock.Setup(m => m.IsAlreadyProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, bool>.Right(processed));
        _inboxMock.Setup(m => m.RegisterProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        _inboxMock.Setup(m => m.RegisterProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SkipsNext_WhenAlreadyProcessed(bool perHandler)
    {
        _options.EnableHandlerLevel = true;
        SetupInbox(processed: true);

        var result = await Execute(perHandler, _messageMock.Object);

        _nextMock.Verify(n => n.Invoke(), Times.Never);
        result.ExpectRight().Should().Be(Unit.Default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChecksInbox_ThenExecutes_ThenRegisters(bool perHandler)
    {
        _options.EnableHandlerLevel = true;
        var calls = new List<string>();
        _inboxMock.Setup(m => m.IsAlreadyProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("check")).ReturnsAsync(Either<Exception, bool>.Right(false));
        _inboxMock.Setup(m => m.IsAlreadyProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("check")).ReturnsAsync(Either<Exception, bool>.Right(false));
        _inboxMock.Setup(m => m.RegisterProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("register")).ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        _inboxMock.Setup(m => m.RegisterProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("register")).ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        _nextMock.Setup(n => n.Invoke())
            .Callback(() => calls.Add("execute")).ReturnsAsync(Either<Exception, object>.Right(new object()));

        await Execute(perHandler, _messageMock.Object);

        calls.Should().Equal("check", "execute", "register");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DoesNotRegister_WhenNextFails(bool perHandler)
    {
        _options.EnableHandlerLevel = true;
        var failure = new Exception();
        _nextMock.Setup(n => n.Invoke()).ReturnsAsync(Either<Exception, object>.Left(failure));

        var result = await Execute(perHandler, _messageMock.Object);

        result.ExpectLeft().Should().BeSameAs(failure);
        VerifyRegistered(Times.Never());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PropagatesLeft_FromIsAlreadyProcessed_WithoutExecuting(bool perHandler)
    {
        _options.EnableHandlerLevel = true;
        var failure = new Exception();
        _inboxMock.Setup(m => m.IsAlreadyProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, bool>.Left(failure));
        _inboxMock.Setup(m => m.IsAlreadyProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, bool>.Left(failure));

        var result = await Execute(perHandler, _messageMock.Object);

        result.ExpectLeft().Should().BeSameAs(failure);
        _nextMock.Verify(n => n.Invoke(), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PropagatesLeft_FromRegisterProcessed(bool perHandler)
    {
        _options.EnableHandlerLevel = true;
        var failure = new Exception();
        _inboxMock.Setup(m => m.RegisterProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(failure));
        _inboxMock.Setup(m => m.RegisterProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(failure));

        var result = await Execute(perHandler, _messageMock.Object);

        result.ExpectLeft().Should().BeSameAs(failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SkipsInbox_ForResultReturningMessages(bool perHandler)
    {
        _options.EnableHandlerLevel = true;

        await Execute(perHandler, new SampleQuery());

        _nextMock.Verify(n => n.Invoke(), Times.Once);
        _inboxMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HandlerLevel_IsOffByDefault_ForNonParallelMessages()
    {
        await Execute(perHandler: true, _messageMock.Object);

        _nextMock.Verify(n => n.Invoke(), Times.Once);
        _inboxMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MessageLevel_CanBeDisabled()
    {
        _options.EnableMessageLevel = false;

        await Execute(perHandler: false, _messageMock.Object);

        _inboxMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ParallelEvent_SkipsMessageLevel()
    {
        _eventOptions.ForEvent<SampleEvent>(EventExecutionMode.Parallel);

        await Execute(perHandler: false, new SampleEvent());

        _nextMock.Verify(n => n.Invoke(), Times.Once);
        _inboxMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ParallelEvent_RunsHandlerLevel_EvenWhenHandlerLevelDisabled()
    {
        _eventOptions.ForEvent<SampleEvent>(EventExecutionMode.Parallel);

        await Execute(perHandler: true, new SampleEvent());

        _inboxMock.Verify(m => m.RegisterProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ParallelEvent_Disabled_SkipsBothLevels()
    {
        _eventOptions.ForEvent<SampleEvent>(EventExecutionMode.Parallel);
        _options.ParallelEventMode = ParallelEventInboxMode.Disabled;
        _options.EnableHandlerLevel = true;

        await Execute(perHandler: true, new SampleEvent());
        await Execute(perHandler: false, new SampleEvent());

        _inboxMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SequentialEvent_UsesMessageLevel()
    {
        await Execute(perHandler: false, new SampleEvent());

        _inboxMock.Verify(m => m.RegisterProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private void VerifyRegistered(Times times)
    {
        _inboxMock.Verify(m => m.RegisterProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()), times);
        _inboxMock.Verify(m => m.RegisterProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()), times);
    }

    private Task<Either<Exception, object>> Execute(bool perHandler, IMessage message)
    {
        var middleware = new InboxMessageProcessingMiddleware(_inboxMock.Object, _options, _eventOptions);

        return perHandler
            ? middleware.ExecuteAsync(_handlerMock.Object, message, _contextMock.Object, _nextMock.Object, CancellationToken.None)
            : middleware.ExecuteAsync(message, _contextMock.Object, _nextMock.Object, CancellationToken.None);
    }
}
