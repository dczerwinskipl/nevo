using LanguageExt;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Transactions;
using NEvo.Messaging.Tests.Transactions;
using Polly;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Tests.Handling.Middleware;

public class PollyPolicyMessageProcessingMiddlewareTests
{
    private readonly Mock<IPollyMessageHandlingPolicyProvider> _policyProviderMock = new();
    private readonly Mock<IAsyncPolicy<Either<Exception, object>>> _policyMock = new();
    private readonly Mock<Func<Task<Either<Exception, object>>>> _nextMock = new();
    private readonly PollyPolicyMessageProcessingMiddleware _middleware;

    public PollyPolicyMessageProcessingMiddlewareTests()
    {
        _middleware = new PollyPolicyMessageProcessingMiddleware(_policyProviderMock.Object);
        _policyProviderMock.Setup(x => x.For(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>()))
                           .Returns(_policyMock.Object);
        _policyMock.Setup(p => p.ExecuteAsync(It.IsAny<Func<Task<Either<Exception, object>>>>()))
                   .Returns<Func<Task<Either<Exception, object>>>>((func) => func());
        _nextMock.Setup(n => n.Invoke()).ReturnsAsync(Either<Exception, object>.Right(new object()));
    }

    [Fact]
    public async Task ExecuteAsync_InvokesNext_AndReturnsItsResult()
    {
        // Arrange
        var messageHandlerMock = new Mock<IMessageHandler>();
        var messageMock = new Mock<IMessage>();
        var contextMock = new Mock<IMessageContext>();

        // Act
        var result = await _middleware.ExecuteAsync(messageHandlerMock.Object, messageMock.Object, contextMock.Object, _nextMock.Object, CancellationToken.None);

        // Assert
        _policyProviderMock.Verify(x => x.For(messageHandlerMock.Object, messageMock.Object, contextMock.Object), Times.Once);
        _policyMock.Verify(p => p.ExecuteAsync(It.IsAny<Func<Task<Either<Exception, object>>>>()), Times.Once);
        _nextMock.Verify(n => n.Invoke(), Times.Once);
        result.ExpectRight().Should().NotBeNull();
    }

    [Fact]
    public async Task ExecuteAsync_HandlesPolicyExecutionFailure()
    {
        // Arrange
        var expectedException = new Exception();
        _policyMock.Setup(p => p.ExecuteAsync(It.IsAny<Func<Task<Either<Exception, object>>>>()))
                   .ReturnsAsync(Either<Exception, object>.Left(expectedException));

        // Act
        var result = await _middleware.ExecuteAsync(Mock.Of<IMessageHandler>(), Mock.Of<IMessage>(), Mock.Of<IMessageContext>(), _nextMock.Object, CancellationToken.None);

        // Assert
        result.ExpectLeft().Should().Be(expectedException);
    }

    [Fact]
    public async Task ExecuteAsync_IsPassThroughWithZeroRetries_WhenTransactionIsActive()
    {
        var context = new MessageContext(new Dictionary<string, string>(), Mock.Of<IServiceProvider>());
        using var ambient = AmbientTransactionTestSupport.Attach(context, Mock.Of<ITransactionBoundary>());
        var middleware = new PollyPolicyMessageProcessingMiddleware(RetryingProvider());
        var calls = 0;

        var result = await middleware.ExecuteAsync(Mock.Of<IMessageHandler>(), Mock.Of<IMessage>(), context,
            () => { calls++; return Task.FromResult(Either<Exception, object>.Left(new Exception())); }, CancellationToken.None);

        result.ExpectLeft();
        calls.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteAsync_Retries_WhenNoTransactionIsActive()
    {
        var context = new MessageContext(new Dictionary<string, string>(), Mock.Of<IServiceProvider>());
        var middleware = new PollyPolicyMessageProcessingMiddleware(RetryingProvider());
        var calls = 0;

        await middleware.ExecuteAsync(Mock.Of<IMessageHandler>(), Mock.Of<IMessage>(), context,
            () => { calls++; return Task.FromResult(Either<Exception, object>.Left(new Exception())); }, CancellationToken.None);

        calls.Should().Be(4);
    }

    [Fact]
    public async Task ExecuteAsync_StopsRetrying_OnceATransactionBecameActive()
    {
        var context = new MessageContext(new Dictionary<string, string>(), Mock.Of<IServiceProvider>());
        using var ambient = AmbientTransactionTestSupport.Enter(context, out var scope);
        var middleware = new PollyPolicyMessageProcessingMiddleware(RetryingProvider());
        var calls = 0;

        await middleware.ExecuteAsync(Mock.Of<IMessageHandler>(), Mock.Of<IMessage>(), context, () =>
        {
            calls++;
            AmbientTransactionTestSupport.Attach(scope, context, Mock.Of<ITransactionBoundary>(b => b.IsRollbackOnly));
            return Task.FromResult(Either<Exception, object>.Left(new Exception()));
        }, CancellationToken.None);

        calls.Should().Be(1);
    }

    private static IPollyMessageHandlingPolicyProvider RetryingProvider()
        => Mock.Of<IPollyMessageHandlingPolicyProvider>(p => p.For(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>())
            == Policy<Either<Exception, object>>.HandleResult(r => r.IsLeft).RetryAsync(3));
}
