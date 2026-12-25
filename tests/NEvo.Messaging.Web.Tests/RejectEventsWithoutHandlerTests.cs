using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Web.Tests;

public sealed class RejectEventsWithoutHandlerTests
{
    public record Heard : Event;

    public record Unheard : Event;

    public class HeardHandler : IEventHandler<Heard>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Heard message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.OK)]
    [InlineData(true, HttpStatusCode.InternalServerError)]
    public async Task AnEventWithoutAHandler_IsAFailureOnlyWhenTheHostRejectsIt(bool reject, HttpStatusCode status)
    {
        var response = await Dispatch(new Unheard(), o => o.RejectEventsWithoutHandler = reject);

        response.StatusCode.Should().Be(status);
        if (reject)
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("nevoOutcome").GetString().Should().Be("failed");
            problem.GetProperty("detail").GetString().Should().Contain("No handler found").And.Contain(nameof(Unheard));
        }
    }

    [Fact]
    public async Task AnEventWithAHandler_IsNotRejected()
        => (await Dispatch(new Heard(), o => o.RejectEventsWithoutHandler = true)).StatusCode.Should().Be(HttpStatusCode.OK);

    [Fact]
    public void TheDefaultIsOff() => new MessagesEndpointOptions().RejectEventsWithoutHandler.Should().BeFalse();

    private static async Task<HttpResponseMessage> Dispatch(IMessage message, Action<MessagesEndpointOptions> configure)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddMessages();
        builder.Services.AddEvents();
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(HeardHandler)));
        await using var app = builder.Build();
        app.MapMessagesEndpoints(configure, "");
        await app.StartAsync();

        var envelope = app.Services.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders()))
            .Match(Right: dto => dto, Left: ex => throw ex);
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        return await http.PostAsJsonAsync("dispatch", envelope);
    }
}
