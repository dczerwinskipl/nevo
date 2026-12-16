using LanguageExt;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;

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

    private sealed class UnresolvableHandler(IDisposable dependency) : IEventHandler<Event>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Event message, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            dependency.Dispose();
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }
}
