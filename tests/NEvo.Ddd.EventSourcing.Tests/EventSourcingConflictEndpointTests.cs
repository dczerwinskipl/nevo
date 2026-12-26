using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NEvo.Ddd.EventSourcing.Tests;

public class EventSourcingConflictEndpointTests
{
    [Fact]
    public async Task CommandThatLosesTheStream_Is409()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddEvents();
        builder.Services.AddSingleton<IEventStreamStore, OvertakenStore>();
        builder.Services.AddEventSourcing(typeof(Document));
        await using var app = builder.Build();
        app.MapCommandEndpoint<CreateDocument>("/documents");
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var id = Guid.NewGuid();

        var response = await http.PostAsJsonAsync("/documents", new { documentId = id, data = "mine" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync());
        var members = (await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>())!;
        members["detail"].GetString().Should().Be(
            $"Concurrency conflict appending to stream '{id}': expected the stream not to exist yet, but the stream is currently at version 1.");
        members["nevoOutcome"].GetString().Should().Be("refused");
        members["nevoCode"].GetString().Should().Be("concurrency-conflict");
    }

    /// <summary>Somebody else writes the stream between the load and the append: the store's own version check refuses the append.</summary>
    private sealed class OvertakenStore : IEventStreamStore
    {
        private readonly FakeEventStore _store = new();

        public EitherAsync<Exception, Unit> AppendEventsAsync<TAggregate, TId>(TId streamId, IEnumerable<IAggregateEvent<TAggregate, TId>> events,
            ExpectedStreamState expectedState, CancellationToken cancellationToken)
            where TAggregate : IAggregateRoot<TId>
            where TId : notnull
        {
            var written = events.ToList();
            return _store.AppendEventsAsync(streamId, written, expectedState, cancellationToken)
                .Bind(_ => _store.AppendEventsAsync(streamId, written, expectedState, cancellationToken));
        }

        public EitherAsync<Exception, Option<(IEnumerable<IAggregateEvent<TAggregate, TId>> Events, int Version)>> LoadEventsStreamAsync<TAggregate, TId>(
            TId streamId, CancellationToken cancellationToken)
            where TAggregate : IAggregateRoot<TId>
            where TId : notnull
            => _store.LoadEventsStreamAsync<TAggregate, TId>(streamId, cancellationToken);
    }
}
