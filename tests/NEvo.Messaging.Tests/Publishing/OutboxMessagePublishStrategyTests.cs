using LanguageExt;
using NEvo.Messaging.Context;
using NEvo.Messaging.Publishing.External;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Tests.Publishing;

public class OutboxMessagePublishStrategyTests
{
    private readonly Mock<IMessageOutbox> _outboxMock = new();
    private readonly Mock<IMessageEnvelopeMapper> _mapperMock = new();
    private readonly IMessage _message = Mock.Of<IMessage>();
    private readonly MessageContext _context = new(new Dictionary<string, string> { ["key"] = "value" }, Mock.Of<IServiceProvider>());

    [Fact]
    public async Task PublishAsync_SavesMappedEnvelope_ToOutbox()
    {
        var dto = new MessageEnvelopeDto(Guid.NewGuid(), "type", "payload", _context.Headers);
        _mapperMock.Setup(m => m.ToMessageEnvelopeDTO(It.Is<MessageEnvelope>(e => e.Message == _message && e.Headers.Count == 1 && e.Headers["key"] == "value"))).Returns(dto);

        _outboxMock.Setup(o => o.SaveMessageAsync(dto, It.IsAny<CancellationToken>())).ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));

        var result = await Publish();

        result.ExpectRight().Should().Be(Unit.Default);
        _outboxMock.Verify(o => o.SaveMessageAsync(dto, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_PersistsStrippedHeaders()
    {
        var context = new MessageContext(
            new Dictionary<string, string> { ["key"] = "value", ["nevo-auth-Subject"] = "s", ["user-context"] = "u" },
            Mock.Of<IServiceProvider>());
        MessageEnvelope? mapped = null;
        _mapperMock.Setup(m => m.ToMessageEnvelopeDTO(It.IsAny<MessageEnvelope>()))
            .Callback<MessageEnvelope>(e => mapped = e)
            .Returns(new MessageEnvelopeDto(Guid.NewGuid(), "type", "payload", new MessageContextHeaders()));
        _outboxMock.Setup(o => o.SaveMessageAsync(It.IsAny<MessageEnvelopeDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));

        (await new OutboxMessagePublishStrategy(_outboxMock.Object, _mapperMock.Object)
            .PublishAsync(_message, context, CancellationToken.None)).ExpectRight();

        mapped!.Headers.Keys.Should().BeEquivalentTo("key");
    }

    [Fact]
    public async Task PublishAsync_ReturnsMappingFailure_WithoutSaving()
    {
        var failure = new Exception();
        _mapperMock.Setup(m => m.ToMessageEnvelopeDTO(It.IsAny<MessageEnvelope>())).Returns(failure);

        var result = await Publish();

        result.ExpectLeft().Should().BeSameAs(failure);
        _outboxMock.Verify(o => o.SaveMessageAsync(It.IsAny<MessageEnvelopeDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private Task<Either<Exception, Unit>> Publish()
        => new OutboxMessagePublishStrategy(_outboxMock.Object, _mapperMock.Object)
            .PublishAsync(_message, _context, CancellationToken.None);
}
