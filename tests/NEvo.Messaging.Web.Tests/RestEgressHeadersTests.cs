using NEvo.Messaging.Context;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Web.Tests;

public class RestEgressHeadersTests
{
    private readonly Mock<IRestMessageClientFactory> _factory = new();
    private readonly Mock<IRestMessageClientService> _client = new();
    private readonly Mock<IMessageEnvelopeMapper> _mapper = new();
    private readonly IMessage _message = Mock.Of<IMessage>();
    private MessageEnvelope? _mapped;

    public RestEgressHeadersTests()
    {
        _mapper.Setup(m => m.ToMessageEnvelopeDTO(It.IsAny<MessageEnvelope>()))
            .Callback<MessageEnvelope>(e => _mapped = e)
            .Returns((MessageEnvelope e) => new MessageEnvelopeDto(Guid.NewGuid(), "t", "p", e.Headers));
        _factory.Setup(f => f.CreateFor(It.IsAny<IMessage>())).Returns(_client.Object);
        _client.Setup(c => c.DispatchAsync(It.IsAny<MessageEnvelopeDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Unit.Default);
        _client.Setup(c => c.DispatchAsync<string>(It.IsAny<MessageEnvelopeDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");
    }

    [Fact]
    public async Task Dispatch_SendsDispatchingContextHeaders()
    {
        // Ordinary headers of the dispatching context are sent as they are.
        var context = Context(new() { ["CorrelationId"] = "c-1", ["Custom"] = "v" });

        (await Strategy().DispatchAsync(_message, context, CancellationToken.None)).IsRight.Should().BeTrue();

        _mapped!.Headers.Should().BeEquivalentTo(new Dictionary<string, string> { ["CorrelationId"] = "c-1", ["Custom"] = "v" });
    }

    [Fact]
    public async Task Dispatch_StripsReservedHeaders_AndLeavesContextUntouched()
    {
        var context = Context(new()
        {
            ["CorrelationId"] = "c-1",
            ["nevo-auth-Subject"] = "s",
            ["NEVO-AUTH-x"] = "x",
            ["User-Context"] = "u",
        });

        (await Strategy().DispatchAsync(_message, context, CancellationToken.None)).IsRight.Should().BeTrue();

        _mapped!.Headers.Keys.Should().BeEquivalentTo("CorrelationId");
        context.Headers.Should().HaveCount(4);
    }

    [Fact]
    public async Task DispatchWithResult_StripsReservedHeaders_AndKeepsOrdinaryOnes()
    {
        var context = Context(new() { ["CorrelationId"] = "c-1", ["nevo-auth-Subject"] = "s", ["user-context"] = "u" });

        (await Strategy().DispatchAsync(Mock.Of<IMessage<string>>(), context, CancellationToken.None)).IsRight.Should().BeTrue();

        _mapped!.Headers.Keys.Should().BeEquivalentTo("CorrelationId");
    }

    private RestExternalMessageDispatchStrategy Strategy() => new(_factory.Object, _mapper.Object);

    private static MessageContext Context(Dictionary<string, string> headers) => new(headers, Mock.Of<IServiceProvider>());
}
