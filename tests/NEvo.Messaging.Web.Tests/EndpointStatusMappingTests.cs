using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;
using NEvo.Transactions;

namespace NEvo.Messaging.Web.Tests;

public sealed class EndpointStatusMappingTests : IAsyncLifetime
{
    public record TestCommand : Command;
    public record TestQuery(string? Name = null) : Query<string>;
    private record TestMessage : Message;
    private record TestEvent : Event;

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

    private const string General = "The data was changed meanwhile. Look again and repeat.";

    private static ConcurrencyConflictException Conflict => new(innerException: new TimeoutException("store text"));

    /// <summary>Rows 2 to 9 of the answer table; the detail of a 409 is null for another status.</summary>
    public static TheoryData<Exception, HttpStatusCode, string?> Answers => new()
    {
        // row 2: the outermost 403 and 404 keep their status, whatever their cause
        { new UnauthorizedAccessException("no", Conflict), HttpStatusCode.Forbidden, null },
        { new ResourceNotFoundException("gone"), HttpStatusCode.NotFound, null },
        // row 3
        { Conflict, HttpStatusCode.Conflict, General },
        { new SubConflict("Role 'x' changed."), HttpStatusCode.Conflict, "Role 'x' changed." },
        // row 4
        { new InvalidOperationException("wrapper", new UnauthorizedAccessException("no", Conflict)), HttpStatusCode.InternalServerError, null },
        { new AggregateException(new UnauthorizedAccessException("no")), HttpStatusCode.InternalServerError, null },
        { new AggregateException(new ResourceNotFoundException("gone")), HttpStatusCode.InternalServerError, null },
        // row 5
        { new TransactionCommitOutcomeUncertainException(Guid.NewGuid(), "unknown", Conflict), HttpStatusCode.InternalServerError, null },
        { new AggregateException(new TransactionCommitOutcomeUncertainException(Guid.NewGuid(), "unknown", Conflict)), HttpStatusCode.InternalServerError, null },
        // row 6
        { new AggregateException(Conflict), HttpStatusCode.Conflict, General },
        { new AggregateException(new AggregateException(new InvalidOperationException("wrapper", Conflict))), HttpStatusCode.Conflict, General },
        // row 7
        { new AggregateException(Conflict, Conflict), HttpStatusCode.InternalServerError, null },
        { new AggregateException(Conflict, new InvalidOperationException("other")), HttpStatusCode.InternalServerError, null },
        // row 8
        { new InvalidOperationException("wrapper", Conflict), HttpStatusCode.Conflict, General },
        // row 9, also the only error of an event that is not a conflict
        { new AggregateException(new InvalidOperationException("boom")), HttpStatusCode.InternalServerError, null },
    };

    private class SubConflict(string m) : ConcurrencyConflictException(m);

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task CommandQueryAndDispatchedCommand_FollowTheAnswerTable(Exception left, HttpStatusCode expected, string? detail)
    {
        _commands.Setup(c => c.DispatchAsync(It.IsAny<Command>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(left));
        _queries.Setup(q => q.DispatchAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, string>.Left(left));
        _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(left));
        _mapper.Setup(m => m.ToMessageEnvelope(It.IsAny<MessageEnvelopeDto>()))
            .Returns(() => new MessageEnvelope(new TestCommand(), _incoming));

        foreach (var response in new[] { await _http.PostAsJsonAsync("/cmd", new { }), await _http.GetAsync("/qry"), await Dispatch() })
        {
            var body = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(expected, body);
            if (detail is not null)
                ShouldBeTheConflictAnswer(body, detail);
            else
                body.Should().NotContain("nevoCode").And.NotContain("nevoOutcome");
        }
    }

    // Row 1
    [Theory]
    [MemberData(nameof(Answers))]
    public async Task DispatchedEvent_IsNeverARefusal(Exception left, HttpStatusCode answer, string? detail)
    {
        _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(left));
        _mapper.Setup(m => m.ToMessageEnvelope(It.IsAny<MessageEnvelopeDto>()))
            .Returns(() => new MessageEnvelope(new TestEvent(), _incoming));

        var response = await Dispatch();

        response.StatusCode.Should().Be(detail is null ? answer : HttpStatusCode.InternalServerError);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("nevoOutcome");
    }

    // NEvo.Iam.Identity.Tests compares the same members for its own mapping, so the two cannot drift apart.
    private static void ShouldBeTheConflictAnswer(string body, string detail)
    {
        var members = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body)!;
        members.Keys.Should().BeEquivalentTo("type", "title", "status", "detail", "nevoOutcome", "nevoCode");
        members["type"].GetString().Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        members["title"].GetString().Should().Be("Conflict");
        members["status"].GetInt32().Should().Be(409);
        members["detail"].GetString().Should().Be(detail);
        members["nevoOutcome"].GetString().Should().Be("refused");
        members["nevoCode"].GetString().Should().Be("concurrency-conflict");
    }

    [Fact]
    public void Package_HasNoReferenceToEfCore()
        => typeof(Microsoft.AspNetCore.Routing.RoutesExtensions).Assembly.GetReferencedAssemblies()
            .Should().NotContain(a => a.Name!.Contains("EntityFramework"));

    private Task<HttpResponseMessage> Dispatch()
        => _http.PostAsJsonAsync("/api/messages/dispatch", new MessageEnvelopeDto(Guid.NewGuid(), "t", "p", new MessageContextHeaders()));
}
