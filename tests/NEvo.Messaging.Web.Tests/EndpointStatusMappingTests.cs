using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Web.Tests;

public sealed class EndpointStatusMappingTests : IAsyncLifetime
{
    public record TestCommand : Command;
    public record TestQuery(string? Name = null) : Query<string>;
    private record TestMessage : Message;

    private readonly Mock<ICommandDispatcher> _commands = new();
    private readonly Mock<IQueryDispatcher> _queries = new();
    private readonly Mock<IMessageProcessor> _processor = new();
    private readonly Mock<IMessageEnvelopeMapper> _mapper = new();
    private readonly Mock<IInboundHeaderPolicy> _policy = new();
    private readonly MessageContextHeaders _incoming = new();
    private WebApplication _app = null!;
    private HttpClient _http = null!;
    private IMessageContext? _seenContext;

    public async Task InitializeAsync()
    {
        _policy.Setup(p => p.Admit(It.IsAny<IReadOnlyList<string>>(), It.IsAny<IMessageContext>())).Returns(Unit.Default);
        _mapper.Setup(m => m.ToMessageEnvelope(It.IsAny<MessageEnvelopeDto>()))
            .Returns(() => new MessageEnvelope(new TestMessage(), _incoming));
        _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback<IMessage, IMessageContext, CancellationToken>((_, c, _) => _seenContext = c)
            .ReturnsAsync(Unit.Default);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddMessages();
        builder.Services.AddSingleton(_commands.Object);
        builder.Services.AddSingleton(_queries.Object);
        builder.Services.AddSingleton(_processor.Object);
        builder.Services.AddSingleton(_mapper.Object);
        builder.Services.AddSingleton(_policy.Object);
        _app = builder.Build();
        _app.MapMessagesEndpoints();
        _app.MapCommandEndpoint<TestCommand>("/cmd");
        _app.MapQueryEndpoint<TestQuery, string>("/qry");
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    public static TheoryData<Exception, HttpStatusCode> Mappings => new()
    {
        { new UnauthorizedAccessException("no"), HttpStatusCode.Forbidden },
        { new InvalidOperationException("sub", new UnauthorizedAccessException()), HttpStatusCode.InternalServerError },
        { new ResourceNotFoundException("gone"), HttpStatusCode.NotFound },
        { new SubNotFound("gone"), HttpStatusCode.NotFound },
        { new SubForbidden(), HttpStatusCode.Forbidden },
        { new KeyNotFoundException("dict"), HttpStatusCode.InternalServerError },
        { new InvalidOperationException("boom"), HttpStatusCode.InternalServerError },
    };

    private class SubNotFound(string m) : ResourceNotFoundException(m);
    private class SubForbidden : UnauthorizedAccessException;

    [Theory]
    [MemberData(nameof(Mappings))]
    public async Task Command_MapsLeftToStatus(Exception left, HttpStatusCode expected)
    {
        _commands.Setup(c => c.DispatchAsync(It.IsAny<Command>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(left));

        (await _http.PostAsJsonAsync("/cmd", new { })).StatusCode.Should().Be(expected);
    }

    [Theory]
    [MemberData(nameof(Mappings))]
    public async Task Query_MapsLeftToStatus(Exception left, HttpStatusCode expected)
    {
        _queries.Setup(q => q.DispatchAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, string>.Left(left));

        var response = await _http.GetAsync("/qry");
        response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [MemberData(nameof(Mappings))]
    public async Task Dispatch_MapsLeftToStatus(Exception left, HttpStatusCode expected)
    {
        _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(left));

        (await Dispatch()).StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Dispatch_StripsReservedHeaders_BeforePolicyAndCopy()
    {
        _incoming["Custom"] = "v";
        _incoming["nevo-auth-Subject"] = "s";
        _incoming["NEVO-AUTH-Other"] = "u";

        (await Dispatch()).StatusCode.Should().Be(HttpStatusCode.OK);

        _policy.Verify(p => p.Admit(
            It.Is<IReadOnlyList<string>>(r => r.OrderBy(x => x).SequenceEqual(new[] { "NEVO-AUTH-Other", "nevo-auth-Subject" })),
            It.IsAny<IMessageContext>()), Times.Once);
        _seenContext!.Headers.Should().ContainKey("Custom");
        _seenContext.Headers.Keys.Should().NotContain(k => ReservedHeaders.IsReserved(k));
    }

    [Fact]
    public async Task Dispatch_PolicyLeft_StopsBeforeHandler()
    {
        _policy.Setup(p => p.Admit(It.IsAny<IReadOnlyList<string>>(), It.IsAny<IMessageContext>()))
            .Returns(Either<Exception, Unit>.Left(new UnauthorizedAccessException("rejected")));

        (await Dispatch()).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        _processor.Verify(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private Task<HttpResponseMessage> Dispatch()
        => _http.PostAsJsonAsync("/api/messages/dispatch", new MessageEnvelopeDto(Guid.NewGuid(), "t", "p", new MessageContextHeaders()));
}
