using LanguageExt;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling.Middleware;
using System.Transactions;

namespace NEvo.Messaging.Tests.Handling.Middleware;

public class TransactionScopeMessageProcessingMiddlewareTests
{
    private readonly TransactionScopeMessageProcessingMiddleware _middleware = new();
    private readonly Mock<Func<Task<Either<Exception, object>>>> _nextMock = new();
    private readonly Mock<IMessageContext> _contextMock = new();

    public TransactionScopeMessageProcessingMiddlewareTests()
    {
        _nextMock.Setup(n => n.Invoke()).ReturnsAsync(Either<Exception, object>.Right(new object()));
        _contextMock.Setup(m => m.GetFeature<ThreadingOptions>()).Returns(new ThreadingOptions());
    }

    [Fact]
    public async Task ExecuteAsync_CompletesTransaction_OnSuccess()
    {
        // Act
        var result = await _middleware.ExecuteAsync(Mock.Of<IMessage>(), _contextMock.Object, _nextMock.Object, CancellationToken.None);

        // Assert
        _nextMock.Verify(n => n.Invoke(), Times.Once);
        result.ExpectRight();
    }

    [Fact]
    public async Task ExecuteAsync_MaintainsFailure_WithoutCompletingTransaction()
    {
        // Arrange
        var expectedException = new Exception();
        _nextMock.Setup(n => n.Invoke()).ReturnsAsync(Either<Exception, object>.Left(expectedException));

        // Act
        var result = await _middleware.ExecuteAsync(Mock.Of<IMessage>(), _contextMock.Object, _nextMock.Object, CancellationToken.None);

        // Assert
        _nextMock.Verify(n => n.Invoke(), Times.Once);
        result.ExpectLeft().Should().Be(expectedException);
    }

    // CURRENT BEHAVIOR: every message gets an ambient TransactionScope and forced single thread.
    // The Task that introduces policy-driven transactions is expected to update these tests.

    [Theory]
    [InlineData(true, TransactionStatus.Committed)]
    [InlineData(false, TransactionStatus.Aborted)]
    public async Task ExecuteAsync_CompletesAmbientTransaction_OnlyOnRight(bool succeeds, TransactionStatus expected)
    {
        TransactionStatus? status = null;
        _nextMock.Setup(n => n.Invoke()).Returns(async () =>
        {
            await Task.Yield();
            Transaction.Current!.TransactionCompleted += (_, args) => status = args.Transaction!.TransactionInformation.Status;
            return succeeds ? Either<Exception, object>.Right(new object()) : Either<Exception, object>.Left(new Exception());
        });

        await _middleware.ExecuteAsync(Mock.Of<IMessage>(), _contextMock.Object, _nextMock.Object, CancellationToken.None);

        status.Should().Be(expected);
        Transaction.Current.Should().BeNull();
    }

    [Fact]
    public async Task ExecuteAsync_ForcesSingleThread_BeforeCallingNext()
    {
        bool? singleThreadInsideNext = null;
        _nextMock.Setup(n => n.Invoke())
            .Callback(() => singleThreadInsideNext = _contextMock.Object.GetThreadingOptions().SingleThread)
            .ReturnsAsync(Either<Exception, object>.Right(new object()));

        await _middleware.ExecuteAsync(Mock.Of<IMessage>(), _contextMock.Object, _nextMock.Object, CancellationToken.None);

        singleThreadInsideNext.Should().BeTrue();
    }
}