using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Web.Tests;

/// <summary>What /dispatch answers today, with the real mapper, pipeline and handlers.</summary>
public sealed class DispatchEndpointTests : IAsyncLifetime
{
    public record RefusedEvent : Event;
    public record ThrowingEvent : Event;
    public record ThrowingCommand : Command;
    public record PlainQuery : Query<string>;

    public class RefusedEventHandler : IEventHandler<RefusedEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(RefusedEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(new InvalidOperationException("event refused"));
    }

    public class ThrowingEventHandler : IEventHandler<ThrowingEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(ThrowingEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => throw new InvalidOperationException("event thrown");
    }

    public class ThrowingCommandHandler : ICommandHandler<ThrowingCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(ThrowingCommand message, IMessageContext messageContext, CancellationToken cancellationToken)
            => throw new InvalidOperationException("command thrown");
    }

    public class PlainQueryHandler : IQueryHandler<PlainQuery, string>
    {
        public Task<Either<Exception, string>> HandleAsync(PlainQuery query, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, string>>("answer");
    }

    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        // Production, so the developer exception page never changes an answer.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddQueries();
        builder.Services.AddEvents();
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(RefusedEventHandler));
            o.Handlers.Add(typeof(ThrowingEventHandler));
            o.Handlers.Add(typeof(ThrowingCommandHandler));
            o.Handlers.Add(typeof(PlainQueryHandler));
        });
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

    // Must stay (C2): the status and the detail of these failures.

    public static TheoryData<IMessage, string> Failures => new()
    {
        { new RefusedEvent(), "event refused" },
        { new ThrowingEvent(), "event thrown" },
        { new ThrowingCommand(), "command thrown" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task HandlerFailure_Answers500_WithTheErrorMessage(IMessage message, string error)
    {
        var response = await Dispatch(Envelope(message));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await Detail(response)).Should().Contain(error);
    }

    [Fact]
    public async Task UnknownMessageType_Answers500()
    {
        var response = await Dispatch(new MessageEnvelopeDto(Guid.NewGuid(), "No.Such.Type, Nowhere", "{}", new MessageContextHeaders()));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await Detail(response)).Should().Be("Type No.Such.Type, Nowhere could not be resolved.");
    }

    // F10. A host that does not opt in to accept a query keeps refusing it (C2), although it has a handler.
    [Fact]
    public async Task Query_Answers500_AlthoughItsHandlerIsRegistered()
    {
        var response = await Dispatch(Envelope(new PlainQuery()));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    // Changes on purpose (F10): the exception ("Sequence contains no matching element") leaves the endpoint today, so
    // outside Development the answer has no body. Later /dispatch answers it with problem details.
    [Fact]
    public async Task Query_AnswerHasNoBody()
    {
        var response = await Dispatch(Envelope(new PlainQuery()));

        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
    }

    // Changes on purpose (F11): the answer does not say yet what kind of failure it was.
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task HandlerFailure_DoesNotSayItsKind(IMessage message, string error)
    {
        var response = await Dispatch(Envelope(message));

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain(error).And.NotContain("nevoOutcome");
    }

    private MessageEnvelopeDto Envelope(IMessage message)
        => _app.Services.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders()))
            .Match(Right: dto => dto, Left: ex => throw ex);

    private Task<HttpResponseMessage> Dispatch(MessageEnvelopeDto envelope)
        => _http.PostAsJsonAsync("/api/messages/dispatch", envelope);

    private static async Task<string?> Detail(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
}
