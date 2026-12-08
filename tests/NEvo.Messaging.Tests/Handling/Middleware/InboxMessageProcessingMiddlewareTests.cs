using LanguageExt;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Messaging.Tests.Handling.Middleware;

public class InboxMessageProcessingMiddlewareTests
{
    private readonly Mock<IMessage> _messageMock = new();
    private readonly Mock<IMessageHandler> _messageHandlerMock = new();
    private readonly Mock<IMessageContext> _contextMock = new();
    private readonly Mock<IMessageInbox> _messageInboxMock = new();
    private readonly Mock<Func<Task<Either<Exception, object>>>> _nextMock = new();

    public InboxMessageProcessingMiddlewareTests()
    {
        _nextMock.Setup(n => n.Invoke()).ReturnsAsync(Either<Exception, object>.Right(new object()));
        _contextMock.Setup(m => m.GetFeature<ThreadingOptions>()).Returns(new ThreadingOptions());
    }

    [Fact]
    public async Task ExecuteAsync_WithMessage_SkipsNext_IfAlreadyProcessed()
    {
        // Arrange
        _messageInboxMock.Setup(m => m.IsAlreadyProcessed(_messageMock.Object, _contextMock.Object)).Returns(true);
        var middleware = new InboxMessageProcessingMiddleware(_messageInboxMock.Object);

        // Act
        var result = await middleware.ExecuteAsync(_messageMock.Object, _contextMock.Object, _nextMock.Object, CancellationToken.None);

        // Assert
        _nextMock.Verify(n => n.Invoke(), Times.Never);
        result.ExpectRight().Should().Be(Unit.Default);
    }

    [Fact]
    public async Task ExecuteAsync_WithMessage_CallsNext_IfNotAlreadyProcessed()
    {
        // Arrange
        _messageInboxMock.Setup(m => m.IsAlreadyProcessed(_messageMock.Object, _contextMock.Object)).Returns(false);
        var middleware = new InboxMessageProcessingMiddleware(_messageInboxMock.Object);

        // Act
        await middleware.ExecuteAsync(_messageMock.Object, _contextMock.Object, _nextMock.Object, CancellationToken.None);

        // Assert
        _nextMock.Verify(n => n.Invoke(), Times.Once);
        _messageInboxMock.Verify(m => m.RegisterProcessedAsync(_messageMock.Object, _contextMock.Object), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WithMessageHandler_SkipsNext_IfAlreadyProcessed()
    {
        // Arrange
        _messageInboxMock.Setup(m => m.IsAlreadyProcessed(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object)).Returns(true);
        var middleware = new InboxMessageProcessingMiddleware(_messageInboxMock.Object);

        // Act
        var result = await middleware.ExecuteAsync(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object, _nextMock.Object, CancellationToken.None);

        // Assert
        _nextMock.Verify(n => n.Invoke(), Times.Never);
        result.ExpectRight().Should().Be(Unit.Default);
    }

    [Fact]
    public async Task ExecuteAsync_WithMessageHandler_CallsNext_IfNotAlreadyProcessed()
    {
        // Arrange
        _messageInboxMock.Setup(m => m.IsAlreadyProcessed(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object)).Returns(false);
        var middleware = new InboxMessageProcessingMiddleware(_messageInboxMock.Object);

        // Act
        await middleware.ExecuteAsync(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object, _nextMock.Object, CancellationToken.None);

        // Assert
        _nextMock.Verify(n => n.Invoke(), Times.Once);
        _messageInboxMock.Verify(m => m.RegisterProcessedAsync(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object), Times.Once);
    }

    // CURRENT BEHAVIOR: synchronous check, registration after a successful next(), and forced single thread.
    // Tasks that rework the inbox contract or replace ForceSingleThread() are expected to update these tests.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_ChecksInbox_ThenExecutes_ThenRegisters(bool perHandler)
    {
        var calls = new List<string>();
        _messageInboxMock.Setup(m => m.IsAlreadyProcessed(_messageMock.Object, _contextMock.Object))
            .Callback(() => calls.Add("check")).Returns(false);
        _messageInboxMock.Setup(m => m.IsAlreadyProcessed(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object))
            .Callback(() => calls.Add("check")).Returns(false);
        _messageInboxMock.Setup(m => m.RegisterProcessedAsync(_messageMock.Object, _contextMock.Object))
            .Callback(() => calls.Add("register")).ReturnsAsync(Unit.Default);
        _messageInboxMock.Setup(m => m.RegisterProcessedAsync(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object))
            .Callback(() => calls.Add("register")).ReturnsAsync(Unit.Default);
        _nextMock.Setup(n => n.Invoke())
            .Callback(() => calls.Add("execute")).ReturnsAsync(Either<Exception, object>.Right(new object()));

        await Execute(perHandler);

        calls.Should().Equal("check", "execute", "register");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_DoesNotRegister_WhenNextFails(bool perHandler)
    {
        var failure = new Exception();
        _nextMock.Setup(n => n.Invoke()).ReturnsAsync(Either<Exception, object>.Left(failure));

        var result = await Execute(perHandler);

        result.ExpectLeft().Should().BeSameAs(failure);
        _messageInboxMock.Verify(m => m.RegisterProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>()), Times.Never);
        _messageInboxMock.Verify(m => m.RegisterProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>()), Times.Never);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExecuteAsync_ForcesSingleThread(bool perHandler, bool alreadyProcessed)
    {
        _messageInboxMock.Setup(m => m.IsAlreadyProcessed(_messageMock.Object, _contextMock.Object)).Returns(alreadyProcessed);
        _messageInboxMock.Setup(m => m.IsAlreadyProcessed(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object)).Returns(alreadyProcessed);

        await Execute(perHandler);

        _contextMock.Object.GetThreadingOptions().SingleThread.Should().BeTrue();
    }

    private Task<Either<Exception, object>> Execute(bool perHandler)
    {
        var middleware = new InboxMessageProcessingMiddleware(_messageInboxMock.Object);

        return perHandler
            ? middleware.ExecuteAsync(_messageHandlerMock.Object, _messageMock.Object, _contextMock.Object, _nextMock.Object, CancellationToken.None)
            : middleware.ExecuteAsync(_messageMock.Object, _contextMock.Object, _nextMock.Object, CancellationToken.None);
    }
}
