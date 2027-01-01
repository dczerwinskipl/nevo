using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Operations;
using NEvo.Transactions;

namespace NEvo.Messaging.Web.Tests;

public sealed class RepeatableOperationHttpTests : IAsyncLifetime
{
    public sealed record SavedItem(Guid Version);
    public sealed record RepeatableItemCommand(string Name, Guid OperationId) : Command<SavedItem>, IRepeatableMessage;
    public record UnsealedRepeatableItemCommand(string Name, Guid OperationId) : Command<SavedItem>, IRepeatableMessage;
    public sealed record RepeatableJsonCommand(JsonElement Payload, Guid OperationId) : Command<SavedItem>, IRepeatableMessage;
    public sealed record OrdinaryItemCommand(string Name) : Command<SavedItem>;

    private sealed class Behavior
    {
        public Func<Either<Exception, SavedItem>> OnRepeatable { get; set; } = () => new SavedItem(Guid.NewGuid());
        public Func<Either<Exception, SavedItem>> OnOrdinary { get; set; } = () => new SavedItem(Guid.NewGuid());
    }

    private sealed class RepeatableItemHandler(Behavior behavior, InMemoryStore store) : ICommandHandler<RepeatableItemCommand, SavedItem>
    {
        public Task<Either<Exception, SavedItem>> HandleAsync(RepeatableItemCommand command, IMessageContext context, CancellationToken cancellationToken)
        {
            var result = behavior.OnRepeatable();
            if (result.IsLeft)
            {
                // Simulate transaction rollback removing the uncommitted claim before post-rollback refusal write.
                store.Rollback(new OperationKey("user:web", command.OperationId));
            }

            return Task.FromResult(result);
        }
    }

    private sealed class UnsealedRepeatableItemHandler(Behavior behavior) : ICommandHandler<UnsealedRepeatableItemCommand, SavedItem>
    {
        public Task<Either<Exception, SavedItem>> HandleAsync(UnsealedRepeatableItemCommand command, IMessageContext context, CancellationToken cancellationToken)
            => Task.FromResult(behavior.OnRepeatable());
    }

    private sealed class RepeatableJsonHandler(Behavior behavior) : ICommandHandler<RepeatableJsonCommand, SavedItem>
    {
        public Task<Either<Exception, SavedItem>> HandleAsync(RepeatableJsonCommand command, IMessageContext context, CancellationToken cancellationToken)
            => Task.FromResult(behavior.OnRepeatable());
    }

    private sealed class OrdinaryItemHandler(Behavior behavior) : ICommandHandler<OrdinaryItemCommand, SavedItem>
    {
        public Task<Either<Exception, SavedItem>> HandleAsync(OrdinaryItemCommand command, IMessageContext context, CancellationToken cancellationToken)
            => Task.FromResult(behavior.OnOrdinary());
    }

    private sealed class StubCaller : IOperationCaller
    {
        public Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context)
            => "user:web";
    }

    private sealed class InMemoryStore : IOperationStore
    {
        private readonly ConcurrentDictionary<OperationKey, OperationEntry> _entries = new();

        public Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken)
        {
            if (_entries.TryGetValue(entry.Key, out var existing))
            {
                return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.Some(existing));
            }

            _entries[entry.Key] = entry;
            return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.None);
        }

        public Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken)
        {
            _entries[key] = _entries[key] with { Result = result };
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }

        public Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, int>>(0);

        public void Rollback(OperationKey key) => _entries.TryRemove(key, out _);
    }

    private readonly Behavior _behavior = new();
    private readonly InMemoryStore _store = new();
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_behavior);
        builder.Services.AddSingleton(_store);
        builder.Services.AddSingleton<IOperationStore>(_store);
        builder.Services.AddSingleton<IOperationCaller, StubCaller>();
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddOperations();
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(RepeatableItemHandler));
            o.Handlers.Add(typeof(UnsealedRepeatableItemHandler));
            o.Handlers.Add(typeof(RepeatableJsonHandler));
            o.Handlers.Add(typeof(OrdinaryItemHandler));
        });

        _app = builder.Build();
        _app.MapCommandEndpoint<RepeatableItemCommand, SavedItem>("/repeatable");
        _app.MapCommandEndpoint<UnsealedRepeatableItemCommand, SavedItem>("/repeatable-unsealed");
        _app.MapCommandEndpoint<RepeatableJsonCommand, SavedItem>("/repeatable-json");
        _app.MapCommandEndpoint<OrdinaryItemCommand, SavedItem>("/ordinary");
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task MapCommandEndpoint_MalformedOperationId_Returns400WithOperationMalformedCode()
    {
        // Act
        var response = await _http.PostAsJsonAsync("/repeatable", new { name = "oak", operationId = Guid.NewGuid() });
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.RootElement.GetProperty("nevoOutcome").GetString().Should().Be("malformed");
        body.RootElement.GetProperty("nevoCode").GetString().Should().Be("operation.malformed");
    }

    [Fact]
    public async Task MapCommandEndpoint_ReplayOfDoneOperation_ReturnsIdentical200Bytes()
    {
        // Arrange
        var version = Guid.NewGuid();
        _behavior.OnRepeatable = () => new SavedItem(version);
        var payload = new { name = "oak", operationId = Guid.CreateVersion7() };

        // Act
        var first = await _http.PostAsJsonAsync("/repeatable", payload);
        var firstBody = await first.Content.ReadAsStringAsync();
        var second = await _http.PostAsJsonAsync("/repeatable", payload);
        var secondBody = await second.Content.ReadAsStringAsync();

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        secondBody.Should().Be(firstBody);
    }

    [Fact]
    public async Task MapCommandEndpoint_ExhaustedConcurrencyRace_Returns503TryAgainOnlyForRepeatable()
    {
        // Arrange
        _behavior.OnRepeatable = () => new ConcurrencyConflictException("race");
        _behavior.OnOrdinary = () => new ConcurrencyConflictException("race");

        // Act
        var repeatable = await _http.PostAsJsonAsync("/repeatable", new { name = "oak", operationId = Guid.CreateVersion7() });
        var ordinary = await _http.PostAsJsonAsync("/ordinary", new { name = "oak" });
        using var repBody = JsonDocument.Parse(await repeatable.Content.ReadAsStringAsync());
        using var ordBody = JsonDocument.Parse(await ordinary.Content.ReadAsStringAsync());

        // Assert
        repeatable.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        repBody.RootElement.GetProperty("nevoCode").GetString().Should().Be("operation.try-again");

        ordinary.StatusCode.Should().Be(HttpStatusCode.Conflict);
        ordBody.RootElement.GetProperty("nevoCode").GetString().Should().Be("concurrency-conflict");
    }

    [Fact]
    public async Task MapCommandEndpoint_DatabaseTimeout_Returns503TryAgainOnlyForRepeatable()
    {
        // Arrange
        _behavior.OnRepeatable = () => new TimeoutException("timed out");
        _behavior.OnOrdinary = () => new TimeoutException("timed out");

        // Act
        var repeatable = await _http.PostAsJsonAsync("/repeatable", new { name = "oak", operationId = Guid.CreateVersion7() });
        var ordinary = await _http.PostAsJsonAsync("/ordinary", new { name = "oak" });
        using var repBody = JsonDocument.Parse(await repeatable.Content.ReadAsStringAsync());

        // Assert
        repeatable.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        repBody.RootElement.GetProperty("nevoCode").GetString().Should().Be("operation.try-again");

        ordinary.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task MapCommandEndpoint_OutdatedVersionOnRepeatable_Returns409ConcurrencyConflict()
    {
        // Arrange
        _behavior.OnRepeatable = () => new OutdatedVersionException("stale");

        // Act
        var response = await _http.PostAsJsonAsync("/repeatable", new { name = "oak", operationId = Guid.CreateVersion7() });
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        body.RootElement.GetProperty("nevoCode").GetString().Should().Be("concurrency-conflict");
    }

    [Fact]
    public async Task MapCommandEndpoint_JsonElementPayloadWithDifferentJsonSameId_Returns409OperationReused()
    {
        // Arrange
        var version = Guid.NewGuid();
        _behavior.OnRepeatable = () => new SavedItem(version);
        var opId = Guid.CreateVersion7();

        // Act
        var first = await _http.PostAsJsonAsync("/repeatable-json", new { payload = new { amount = 1 }, operationId = opId });
        var second = await _http.PostAsJsonAsync("/repeatable-json", new { payload = new { amount = 2 }, operationId = opId });
        using var secondBody = JsonDocument.Parse(await second.Content.ReadAsStringAsync());

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        secondBody.RootElement.GetProperty("nevoCode").GetString().Should().Be("operation.reused");
    }

    [Fact]
    public async Task MapCommandEndpoint_UnsealedCommandWithDifferentContentsSameId_Returns409OperationReused()
    {
        // Arrange
        var version = Guid.NewGuid();
        _behavior.OnRepeatable = () => new SavedItem(version);
        var opId = Guid.CreateVersion7();

        // Act
        var first = await _http.PostAsJsonAsync("/repeatable-unsealed", new { name = "oak", operationId = opId });
        var second = await _http.PostAsJsonAsync("/repeatable-unsealed", new { name = "pine", operationId = opId });
        using var secondBody = JsonDocument.Parse(await second.Content.ReadAsStringAsync());

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        secondBody.RootElement.GetProperty("nevoCode").GetString().Should().Be("operation.reused");
    }
}
