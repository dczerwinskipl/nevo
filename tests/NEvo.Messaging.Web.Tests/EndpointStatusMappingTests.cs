using System.Collections.Concurrent;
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
    private readonly RecordingLoggerProvider _logs = new();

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
        builder.Logging.AddProvider(_logs);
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

    // Every row of "What an endpoint answers": status, nevoOutcome and nevoCode.
    public static TheoryData<Exception, HttpStatusCode, string, string?> Answers => new()
    {
        { new MessageRefusedException("room.not-available", "taken"), HttpStatusCode.Conflict, "refused", "room.not-available" },
        { new SubRefused(), HttpStatusCode.Conflict, "refused", "sub.refused" },
        { new ResourceNotFoundException("gone"), HttpStatusCode.NotFound, "not-found", null },
        { new UnauthorizedAccessException("no"), HttpStatusCode.Forbidden, "forbidden", null },
        { new InvalidOperationException("boom"), HttpStatusCode.InternalServerError, "failed", null },
    };

    private class SubRefused() : MessageRefusedException("sub.refused", "no");

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task Command_SaysTheKindOfFailure(Exception left, HttpStatusCode status, string outcome, string? code)
    {
        _commands.Setup(c => c.DispatchAsync(It.IsAny<Command>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(left));

        await AssertAnswer(await _http.PostAsJsonAsync("/cmd", new { }), status, outcome, code, left.Message);
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task Query_SaysTheKindOfFailure(Exception left, HttpStatusCode status, string outcome, string? code)
    {
        _queries.Setup(q => q.DispatchAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, string>.Left(left));

        await AssertAnswer(await _http.GetAsync("/qry"), status, outcome, code, left.Message);
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task Dispatch_SaysTheKindOfFailure(Exception left, HttpStatusCode status, string outcome, string? code)
    {
        DispatchReturns(left);

        await AssertAnswer(await Dispatch(), status, outcome, code, left.Message);
    }

    [Fact]
    public async Task TransientFailure_IsUnavailableOnlyAtDispatch()
    {
        var timeout = new TimeoutException("slow");
        _commands.Setup(c => c.DispatchAsync(It.IsAny<Command>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(timeout));
        _queries.Setup(q => q.DispatchAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, string>.Left(timeout));
        DispatchReturns(timeout);

        await AssertAnswer(await _http.PostAsJsonAsync("/cmd", new { }), HttpStatusCode.InternalServerError, "failed", null, "slow");
        await AssertAnswer(await _http.GetAsync("/qry"), HttpStatusCode.InternalServerError, "failed", null, "slow");
        await AssertAnswer(await Dispatch(), HttpStatusCode.InternalServerError, "unavailable", null, "slow");
    }

    // A thrown exception was a 500 before /dispatch answered it itself; only the new refusal has its own status.
    public static TheoryData<Exception, HttpStatusCode, string, string?> ThrownAnswers => new()
    {
        { new InvalidOperationException("boom"), HttpStatusCode.InternalServerError, "failed", null },
        { new UnauthorizedAccessException("no"), HttpStatusCode.InternalServerError, "failed", null },
        { new ResourceNotFoundException("gone"), HttpStatusCode.InternalServerError, "failed", null },
        { new TimeoutException("slow"), HttpStatusCode.InternalServerError, "unavailable", null },
        { new OperationCanceledException("not by the caller"), HttpStatusCode.InternalServerError, "failed", null },
        { new MessageRefusedException("room.not-available", "taken"), HttpStatusCode.Conflict, "refused", "room.not-available" },
    };

    [Theory]
    [MemberData(nameof(ThrownAnswers))]
    public async Task Dispatch_AnswersAndLogsAThrownException(Exception thrown, HttpStatusCode status, string outcome, string? code)
    {
        _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(thrown);

        await AssertAnswer(await Dispatch(), status, outcome, code, thrown.Message);

        _logs.Errors.Should().ContainSingle(e => e == thrown);
    }

    [Fact]
    public async Task Dispatch_AnswersAnExceptionThrownBeforeProcessing()
    {
        _mapper.Setup(m => m.ToMessageEnvelope(It.IsAny<MessageEnvelopeDto>())).Throws(new FormatException("bad payload"));

        await AssertAnswer(await Dispatch(), HttpStatusCode.InternalServerError, "failed", null, "bad payload");
    }

    [Fact]
    public async Task Dispatch_AbortedRequest_IsNotAnsweredByTheEndpoint()
    {
        var started = new TaskCompletionSource();
        var ended = new TaskCompletionSource();
        _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Returns<IMessage, IMessageContext, CancellationToken>(async (_, _, token) =>
            {
                started.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                    return Unit.Default;
                }
                finally
                {
                    ended.SetResult();
                }
            });
        using var abort = new CancellationTokenSource();

        var call = _http.PostAsJsonAsync("/api/messages/dispatch",
            new MessageEnvelopeDto(Guid.NewGuid(), "t", "p", new MessageContextHeaders()), abort.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await abort.CancelAsync();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await ((Func<Task>)(() => call)).Should().ThrowAsync<OperationCanceledException>();
        await _app.StopAsync();

        _logs.Errors.Should().BeEmpty();
    }

    private void DispatchReturns(Exception left)
        => _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Left(left));

    private static async Task AssertAnswer(HttpResponseMessage response, HttpStatusCode status, string outcome, string? code, string detail)
    {
        response.StatusCode.Should().Be(status);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("detail").GetString().Should().Be(detail);
        problem.GetProperty("nevoOutcome").GetString().Should().Be(outcome);
        (problem.TryGetProperty("nevoCode", out var member) ? member.GetString() : null).Should().Be(code);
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

    /// <summary>Keeps the errors logged under the category of the message endpoints.</summary>
    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<Exception> Errors { get; } = new();

        public ILogger CreateLogger(string categoryName)
            => new Recorder(categoryName == typeof(RoutesExtensions).FullName ? Errors : null);

        public void Dispose()
        {
        }

        private sealed class Recorder(ConcurrentQueue<Exception>? errors) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= LogLevel.Error && exception is not null) errors?.Enqueue(exception);
            }
        }
    }
}
