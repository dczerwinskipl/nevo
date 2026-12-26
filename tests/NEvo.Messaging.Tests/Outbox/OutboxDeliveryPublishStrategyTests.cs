using LanguageExt;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Attributes;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Publishing.Internal;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Tests.Outbox;

public class OutboxDeliveryPublishStrategyTests
{
    private record Changed([property: PartitionKey(Type = "room")] int Number) : Event;
    private record TwoKeys([property: PartitionKey] int First, [property: PartitionKey] int Second) : Event;

    private readonly Mock<IOutboxDeliveryStore> _store = new();
    private readonly Mock<IMessageEnvelopeMapper> _mapper = new();
    private readonly Mock<IMessageHandlerRegistry> _registry = new();
    private readonly Mock<IInternalMessagePublishStrategy> _local = new();
    private readonly OutboxDeliveryOptions _options = new();
    private readonly MessageContext _context = new(
        new Dictionary<string, string> { ["key"] = "value", ["nevo-auth-Subject"] = "s" }, Mock.Of<IServiceProvider>());

    public OutboxDeliveryPublishStrategyTests()
    {
        _mapper.Setup(m => m.ToMessageEnvelopeDTO(It.IsAny<MessageEnvelope>()))
            .Returns((MessageEnvelope e) => new MessageEnvelopeDto(e.Message.Id, "type", "payload", e.Headers));
        _store.Setup(s => s.SaveAsync(It.IsAny<MessageEnvelopeDto>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        _local.Setup(l => l.PublishAsync(It.IsAny<IMessage>(), _context, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        _registry.Setup(r => r.GetMessageHandlers(It.IsAny<Type>())).Returns([Mock.Of<IMessageHandler>()]);
        _options.Route(typeof(Changed), "billing", "stock");
    }

    [Fact]
    public async Task StoresForEveryReceiver_WithTheKeyAndStrippedHeaders_AndThenRunsTheHandlers()
    {
        var calls = new List<string>();
        MessageEnvelopeDto? saved = null;
        IReadOnlyCollection<string>? receivers = null;
        _store.Setup(s => s.SaveAsync(It.IsAny<MessageEnvelopeDto>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .Callback<MessageEnvelopeDto, IReadOnlyCollection<string>, CancellationToken>((m, r, _) =>
            {
                calls.Add("store");
                saved = m;
                receivers = r;
            })
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        _local.Setup(l => l.PublishAsync(It.IsAny<IMessage>(), _context, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("handlers"))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));

        (await Publish(new Changed(4))).ExpectRight();

        calls.Should().Equal("store", "handlers");
        receivers.Should().Equal("billing", "stock");
        saved!.PartitionKey.Should().Be("room:4");
        saved.Headers.Should().ContainKey("key").And.NotContainKey("nevo-auth-Subject");
    }

    [Fact]
    public async Task AFailureOfTheStore_IsReturned_AndNoHandlerRuns()
    {
        var failure = new InvalidOperationException("no store");
        _store.Setup(s => s.SaveAsync(It.IsAny<MessageEnvelopeDto>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(failure));

        (await Publish(new Changed(4))).ExpectLeft().Should().BeSameAs(failure);

        _local.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task TwoKeys_AreAnError_AlsoForAnEventWithoutReceiver()
    {
        (await Publish(new TwoKeys(1, 2))).ExpectLeft().Should().BeOfType<InvalidOperationException>();

        _store.VerifyNoOtherCalls();
        _local.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ACancelledCall_StoresAndRunsNothing()
    {
        var result = await Publish(new Changed(4), new CancellationToken(canceled: true));

        result.ExpectLeft().Should().BeAssignableTo<OperationCanceledException>();
        _store.VerifyNoOtherCalls();
        _local.VerifyNoOtherCalls();
    }

    private Task<Either<Exception, Unit>> Publish(IMessage message, CancellationToken cancellationToken = default)
        => new OutboxDeliveryPublishStrategy(_store.Object, _mapper.Object, _registry.Object, _local.Object, Options.Create(_options))
            .PublishAsync(message, _context, cancellationToken);
}
