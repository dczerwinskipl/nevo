using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions.LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using NEvo.Messaging.Transporting;
using NEvo.Transactions;
using Outcome = LanguageExt.Either<System.Exception, LanguageExt.Unit>;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>What an HTTP caller gets for the same real conflicts.</summary>
public sealed partial class ConcurrencyConflictTests
{
    private const string General = "The data was changed meanwhile. Look again and repeat.";

    private readonly Scenario _scenario = new();

    /// <summary>What the handler of a message sent over HTTP does: such a message cannot carry a delegate.</summary>
    private sealed class Scenario
    {
        public Body Run { get; set; } = (_, _, _) => Task.FromResult(Success);
    }

    private sealed record HttpChange : Command;

    private sealed record RemoteChanged : Event;

    private sealed class HttpChangeHandler(RoomsDb db, IServiceProvider sp, Scenario scenario)
        : ICommandHandler<HttpChange>, IEventHandler<RemoteChanged>
    {
        public Task<Outcome> HandleAsync(HttpChange message, IMessageContext context, CancellationToken token) => scenario.Run(db, sp, context);
        public Task<Outcome> HandleAsync(RemoteChanged message, IMessageContext context, CancellationToken token) => scenario.Run(db, sp, context);
    }

    private sealed class Api(WebApplication app) : IAsyncDisposable
    {
        private readonly HttpClient _http = new() { BaseAddress = new Uri(app.Urls.First()) };

        public Task<HttpResponseMessage> Command() => _http.PostAsJsonAsync("/change", new { });

        public async Task<HttpResponseMessage> Dispatch(Message message)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var envelope = scope.ServiceProvider.GetRequiredService<IMessageEnvelopeMapper>()
                .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders()))
                .Match(dto => dto, error => throw error);
            return await _http.PostAsJsonAsync("/internal/messages/dispatch", envelope);
        }

        public async ValueTask DisposeAsync()
        {
            _http.Dispose();
            await app.DisposeAsync();
        }
    }

    private async Task<Api> Serve(Body run, Action<TransactionalMessagingOptions>? configure = null)
    {
        _scenario.Run = run;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        Register(builder.Services, configure);
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(HttpChangeHandler)));
        var app = builder.Build();
        app.MapMessagesEndpoints();
        app.MapCommandEndpoint<HttpChange>("/change");
        await app.StartAsync();
        return new Api(app);
    }

    private static async Task ShouldBeRefused(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Conflict, body);
        var problem = JsonSerializer.Deserialize<JsonElement>(body);
        problem.GetProperty("detail").GetString().Should().Be(General);
        problem.GetProperty("nevoOutcome").GetString().Should().Be("refused");
        problem.GetProperty("nevoCode").GetString().Should().Be("concurrency-conflict");
    }

    private static async Task ShouldBe(HttpStatusCode status, HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        body.Should().NotContain("nevoCode");
    }

    /// <summary>Stores an order, then publishes an event with this handler.</summary>
    private static Body Publishing(Body handler) => async (db, sp, _) =>
    {
        Write(db);
        await db.SaveChangesAsync();
        return await Publish(sp, new Changed(handler));
    };

    // AC1, AC13
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Http_ACommandThatLosesIs409(bool saves)
    {
        await using var api = await Serve(Lose(saves));

        await ShouldBeRefused(await api.Command());

        RoomName().Should().Be("free");
    }

    // AC2
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Http_AConflictOfAnEventHandlerIs409_AndTheSameCommandSucceedsWhenRepeated(bool saves)
    {
        var attempts = 0;
        await using var api = await Serve(Publishing((db, sp, _) =>
        {
            if (++attempts == 1)
                return Lose(saves)(db, sp, null!);
            ChangeCurrent(db);
            return Task.FromResult(Success);
        }));

        await ShouldBeRefused(await api.Command());
        Orders().Should().Be(0);

        await ShouldBe(HttpStatusCode.OK, await api.Command());
        Orders().Should().Be(1);
        RoomName().Should().Be("taken");
    }

    // AC3
    [Fact]
    public async Task Http_AConflictOfANestedEventIs409()
    {
        await using var api = await Serve(Publishing((_, sp, _) => Publish(sp, new Changed(Lose(saves: true)))));

        await ShouldBeRefused(await api.Command());

        Orders().Should().Be(0);
    }

    // AC4
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Http_AConflictOfAHandlerInItsOwnTransactionIs409(bool saves)
    {
        await using var api = await Serve((_, sp, _) => Publish(sp, new Changed(Lose(saves))),
            o => o.ForHandler<FirstHandler>(TransactionPropagation.RequiresNew));

        await ShouldBeRefused(await api.Command());
    }

    // AC5
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Http_TwoFailingHandlersAre500(bool twoConflicts)
    {
        Body other = (_, _, _) => Task.FromResult<Outcome>(new InvalidOperationException("other"));
        await using var api = await Serve(
            (_, sp, _) => Publish(sp, new ChangedTwice(Lose(saves: true), twoConflicts ? Lose(saves: true) : other)),
            o =>
            {
                o.ForHandler<FirstHandler>(TransactionPropagation.RequiresNew);
                o.ForHandler<SecondHandler>(TransactionPropagation.RequiresNew);
            });

        await ShouldBe(HttpStatusCode.InternalServerError, await api.Command());
    }

    // AC8
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Http_ADispatchedEventThatLosesIs500(bool saves)
    {
        var calls = 0;
        await using var api = await Serve((db, sp, context) =>
        {
            calls++;
            return Lose(saves)(db, sp, context);
        });

        await ShouldBe(HttpStatusCode.InternalServerError, await api.Dispatch(new RemoteChanged()));

        calls.Should().Be(1);
        RoomName().Should().Be("free");
    }

    // AC9
    [Fact]
    public async Task Http_ADispatchedCommandThatLosesIs409()
    {
        await using var api = await Serve(Lose(saves: true));

        await ShouldBeRefused(await api.Dispatch(new HttpChange()));
    }

    // AC10
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 4)]
    public async Task Http_AConflictIs409_AlsoWhenTheRetriesAreUsedUp(bool retry, int handled)
    {
        var calls = 0;
        await using var api = await Serve((db, _, _) =>
        {
            calls++;
            return SaveStale(db);
        }, retry ? RetryConflicts : null);

        await ShouldBeRefused(await api.Command());

        calls.Should().Be(handled);
    }

    // AC14
    [Fact]
    public async Task Http_AnErrorReturnedByACatchOfTheEfExceptionDecidesTheAnswer()
    {
        var caught = false;
        await using var api = await Serve(async (db, _, _) =>
        {
            try
            {
                return await SaveStale(db);
            }
            catch (DbUpdateConcurrencyException)
            {
                caught = true;
                return new ResourceNotFoundException("The room is gone.");
            }
        });

        await ShouldBe(HttpStatusCode.NotFound, await api.Command());

        caught.Should().BeTrue();
    }

    // AC15
    [Fact]
    public async Task Http_AnIgnoredConflictIs409AndNothingIsStored()
    {
        await using var api = await Serve(async (db, sp, context) =>
        {
            (await Publishing(Lose(saves: true))(db, sp, context)).Should().BeLeft();
            return Success;
        });

        await ShouldBeRefused(await api.Command());

        Orders().Should().Be(0);
        RoomName().Should().Be("free");
    }
}
