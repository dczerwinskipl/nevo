using System.Net;
using System.Net.Http.Json;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;
using NEvo.Authorization.Extensibility;

namespace NEvo.Messaging.Web.Tests;

/// <summary>/dispatch with message authorization installed (the real inbound policy).</summary>
public sealed class InboundAuthorizationPolicyTests : IAsyncLifetime
{
    private record TestMessage : Message;

    private sealed class NoAccess : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, AccessSource>>(new AccessSource([], [], [], null));
    }

    private readonly Mock<IMessageProcessor> _processor = new();
    private readonly Mock<IMessageEnvelopeMapper> _mapper = new();
    private readonly MessageContextHeaders _incoming = new();
    private WebApplication _app = null!;
    private HttpClient _http = null!;
    private IMessageContext? _seen;

    public async Task InitializeAsync()
    {
        _mapper.Setup(m => m.ToMessageEnvelope(It.IsAny<MessageEnvelopeDto>()))
            .Returns(() => new MessageEnvelope(new TestMessage(), _incoming));
        _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback<IMessage, IMessageContext, CancellationToken>((_, c, _) => _seen = c)
            .ReturnsAsync(Unit.Default);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddMessages();
        builder.Services.AddSingleton(_processor.Object);
        builder.Services.AddSingleton(_mapper.Object);
        builder.Services.AddNevoAuthorization(b => b.UseAccessProvider<NoAccess>().AddMessageAuthorization());
        _app = builder.Build();
        _app.MapMessagesEndpoints();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("nevo-auth-subject")]
    [InlineData("NEVO-AUTH-Actor")]
    public async Task ReservedHeader_YieldsForbidden_BeforeProcessing(string key)
    {
        _incoming["Custom"] = "v";
        _incoming[key] = "attacker";

        (await Dispatch()).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        _processor.Verify(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OrdinaryHeaders_AreAdmitted_AndNeverCarryReservedKeys()
    {
        _incoming["Custom"] = "v";
        _incoming["user-context"] = "{}"; // not reserved: an ordinary header

        (await Dispatch()).StatusCode.Should().Be(HttpStatusCode.OK);

        _seen!.Headers.Should().ContainKey("Custom");
        _seen.Headers.Keys.Should().NotContain(k => ReservedHeaders.IsReserved(k));
    }

    private Task<HttpResponseMessage> Dispatch()
        => _http.PostAsJsonAsync("/internal/messages/dispatch", new MessageEnvelopeDto(Guid.NewGuid(), "t", "p", new MessageContextHeaders()));
}
