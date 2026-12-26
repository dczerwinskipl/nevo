using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Attributes;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Tests.Events;

/// <summary>
/// Where a published event goes with the real registrations. All of this must stay for applications that register nothing new
/// (C2). F6 (handled in process or stored in the outbox, never both) stays too for an application with only AddOutbox(); it is
/// repaired for the new outbox delivery only.
/// </summary>
public class EventRoutingTests
{
    public record SharedEvent : Event;

    [PrivateMessage]
    public record InternalEvent : Event;

    public sealed class Calls
    {
        public int Count { get; set; }
    }

    public class Handler(Calls calls) : IEventHandler<SharedEvent>, IEventHandler<InternalEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SharedEvent message, IMessageContext messageContext, CancellationToken cancellationToken) => Handle();

        public Task<Either<Exception, Unit>> HandleAsync(InternalEvent message, IMessageContext messageContext, CancellationToken cancellationToken) => Handle();

        private Task<Either<Exception, Unit>> Handle()
        {
            calls.Count++;
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }
    }

    private readonly Calls _calls = new();
    private readonly Mock<IMessageOutbox> _outbox = new();

    public EventRoutingTests()
        => _outbox.Setup(o => o.SaveMessageAsync(It.IsAny<MessageEnvelopeDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Unit.Default);

    [Fact]
    public async Task WithoutOutbox_TheLocalHandlerRuns()
    {
        await Publish(new SharedEvent(), outbox: false, handler: true);

        _calls.Count.Should().Be(1);
        Stored(Times.Never());
    }

    [Fact]
    public async Task WithOutbox_AndNoLocalHandler_TheEventIsStored()
    {
        await Publish(new SharedEvent(), outbox: true, handler: false);

        Stored(Times.Once());
    }

    // F6
    [Fact]
    public async Task WithOutbox_AndALocalHandler_TheEventIsStored_AndTheHandlerDoesNotRun()
    {
        await Publish(new SharedEvent(), outbox: true, handler: true);

        _calls.Count.Should().Be(0);
        Stored(Times.Once());
    }

    [Fact]
    public async Task PrivateEvent_WithOutbox_RunsTheLocalHandler_AndIsNotStored()
    {
        await Publish(new InternalEvent(), outbox: true, handler: true);

        _calls.Count.Should().Be(1);
        Stored(Times.Never());
    }

    private void Stored(Times times)
        => _outbox.Verify(o => o.SaveMessageAsync(It.IsAny<MessageEnvelopeDto>(), It.IsAny<CancellationToken>()), times);

    private async Task Publish(Event @event, bool outbox, bool handler)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddMessages();
        services.AddEvents();
        services.AddSingleton(_calls);
        if (handler)
        {
            services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(Handler)));
        }
        if (outbox)
        {
            services.AddScoped(_ => _outbox.Object);
            services.AddOutbox();
        }

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(@event, CancellationToken.None);

        result.IsRight.Should().BeTrue();
    }
}
