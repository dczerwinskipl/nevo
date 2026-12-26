using LanguageExt;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using NEvo.Messaging.Tests.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Tests.Handling;

public class MessageHandlerAdapterTests
{
    [Fact]
    public async Task HandleAsync_ReturnsLeftWithOriginalException_WhenHandlerThrowsSynchronously()
    {
        var result = await HandleWith<ThrowingHandler>();

        result.ExpectLeft().Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("sync failure");
    }

    [Fact]
    public async Task HandleAsync_ReturnsLeft_WhenHandlerCannotBeConstructed()
    {
        var result = await HandleWith<UnresolvableHandler>();

        result.ExpectLeft().Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task HandleAsync_MarksActiveTransactionRollbackOnly_WhenHandlerThrows()
    {
        var (context, boundary) = ContextWithTransaction();

        var result = await CreateAdapter<ThrowingHandler>().HandleAsync(new Event(), context, CancellationToken.None);

        var error = result.ExpectLeft();
        boundary.Verify(b => b.MarkRollbackOnly(error), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_MarksActiveTransactionRollbackOnly_WhenHandlerReturnsLeft()
    {
        var (context, boundary) = ContextWithTransaction();

        var result = await CreateAdapter<LeftHandler>().HandleAsync(new Event(), context, CancellationToken.None);

        result.ExpectLeft().Message.Should().Be("left");
        boundary.Verify(b => b.MarkRollbackOnly(It.Is<Exception>(e => e.Message == "left")), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_DoesNotTouchTransaction_WhenHandlerSucceeds()
    {
        var (context, boundary) = ContextWithTransaction();

        var result = await CreateAdapter<RightHandler>().HandleAsync(new Event(), context, CancellationToken.None);

        result.ExpectRight();
        boundary.Verify(b => b.MarkRollbackOnly(It.IsAny<Exception?>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_FailsFast_WhenHandlerRequiresTransaction_WithoutTransactionalMessaging()
    {
        var context = new MessageContext(new Dictionary<string, string>(), Mock.Of<IServiceProvider>());

        var result = await CreateAdapter<TransactionalRightHandler>().HandleAsync(new Event(), context, CancellationToken.None);

        result.ExpectLeft().Should().BeOfType<TransactionConfigurationException>();
    }

    [Fact]
    public async Task HandleAsync_TranslatesTheError_BeforeItMarksTheTransactionRollbackOnly()
    {
        var translated = new ConcurrencyConflictException();
        var provider = new Mock<ITransactionProvider>();
        provider.Setup(p => p.TranslateConflict(It.IsAny<Exception>())).Returns(translated);
        var (context, boundary) = ContextWithTransaction(Services(provider.Object));

        var result = await CreateAdapter<LeftHandler>().HandleAsync(new Event(), context, CancellationToken.None);

        result.ExpectLeft().Should().BeSameAs(translated);
        boundary.Verify(b => b.MarkRollbackOnly(translated), Times.Once);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("cannot be built")]
    [InlineData("cannot be asked")]
    public async Task HandleAsync_KeepsTheOriginalError_WithoutAUsableTransactionProvider(string provider)
    {
        var services = new Mock<IServiceProvider>();
        if (provider == "cannot be built")
        {
            services.Setup(s => s.GetService(typeof(ITransactionProvider))).Throws(new InvalidOperationException("cannot build"));
        }
        else if (provider == "cannot be asked")
        {
            var failing = new Mock<ITransactionProvider>();
            failing.Setup(p => p.TranslateConflict(It.IsAny<Exception>())).Throws(new InvalidOperationException("cannot ask"));
            services.Setup(s => s.GetService(typeof(ITransactionProvider))).Returns(failing.Object);
        }

        var (context, _) = ContextWithTransaction(services.Object);

        var result = await CreateAdapter<LeftHandler>().HandleAsync(new Event(), context, CancellationToken.None);

        result.ExpectLeft().Message.Should().Be("left");
    }

    private static IServiceProvider Services(ITransactionProvider provider)
        => Mock.Of<IServiceProvider>(s => s.GetService(typeof(ITransactionProvider)) == provider);

    private static (MessageContext Context, Mock<ITransactionBoundary> Boundary) ContextWithTransaction(IServiceProvider? services = null)
    {
        var context = new MessageContext(new Dictionary<string, string>(), services ?? Mock.Of<IServiceProvider>());
        var boundary = new Mock<ITransactionBoundary>();
        AmbientTransactionTestSupport.Attach(context, boundary.Object);
        return (context, boundary);
    }

    private static MessageHandlerAdapter CreateAdapter<THandler>()
        => new(
            new MessageHandlerDescription("Key", typeof(THandler), typeof(Event), typeof(IEventHandler<>), ReturnType: typeof(Unit),
                Method: typeof(THandler).GetMethod(nameof(ThrowingHandler.HandleAsync))),
            Mock.Of<ILogger<MessageHandlerAdapter>>());

    private static Task<Either<Exception, object>> HandleWith<THandler>()
    {
        var description = new MessageHandlerDescription(
            "Key",
            typeof(THandler),
            typeof(Event),
            typeof(IEventHandler<>),
            ReturnType: typeof(Unit),
            Method: typeof(THandler).GetMethod(nameof(ThrowingHandler.HandleAsync))
        );
        var adapter = new MessageHandlerAdapter(description, Mock.Of<ILogger<MessageHandlerAdapter>>());
        var context = Mock.Of<IMessageContext>(c => c.ServiceProvider == Mock.Of<IServiceProvider>());

        return adapter.HandleAsync(new Event(), context, CancellationToken.None);
    }

    private sealed class ThrowingHandler : IEventHandler<Event>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Event message, IMessageContext messageContext, CancellationToken cancellationToken)
            => throw new InvalidOperationException("sync failure");
    }

    private sealed class LeftHandler : IEventHandler<Event>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Event message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult(Either<Exception, Unit>.Left(new InvalidOperationException("left")));
    }

    private sealed class RightHandler : IEventHandler<Event>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Event message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
    }

    [Transactional(TransactionPropagation.RequiresNew)]
    private sealed class TransactionalRightHandler : IEventHandler<Event>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Event message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
    }

    private sealed class UnresolvableHandler(IDisposable dependency) : IEventHandler<Event>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Event message, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            dependency.Dispose();
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }
}
