using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Transactions;

namespace NEvo.Messaging.Web.Tests;

public sealed class CommandResultAndHttpResultsTests : IAsyncLifetime
{
    public sealed record CreateThing(string Name) : Command<CreatedThing>;
    public sealed record CreatedThing(Guid Id, string Name);
    public sealed record VoidCommand : Command;

    private readonly Mock<ICommandDispatcher> _commands = new();
    private Func<Either<Exception, CreatedThing>> _directResult = () => new CreatedThing(Guid.Empty, "direct");
    private Func<Either<Exception, Unit>> _directUnitResult = () => Unit.Default;
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_commands.Object);
        _app = builder.Build();
        _app.MapCommandEndpoint<CreateThing, CreatedThing>("/things");
        _app.MapCommandEndpoint<VoidCommand>("/void");
        _app.MapGet("/direct", () => _directResult().ToHttpResult());
        _app.MapGet("/direct-unit", () => _directUnitResult().ToHttpResult());
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public void AddRestMessageDispatcher_WithCommandReturningResult_ThrowsArgumentException()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddRestMessageDispatcher(
            c =>
            {
                c.Name = "remote";
                c.BaseAddress = new Uri("https://remote.example/internal/messages/");
            },
            typeof(CreateThing));

        // Assert
        act.Should().Throw<ArgumentException>()
            .WithMessage($"*{nameof(CreateThing)}*");
    }

    [Fact]
    public async Task MapCommandEndpoint_CommandWithResult_Returns200WithJsonPayload()
    {
        // Arrange
        var expected = new CreatedThing(Guid.NewGuid(), "Widget");
        _commands.Setup(c => c.DispatchAsync(It.IsAny<Command<CreatedThing>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        // Act
        var response = await _http.PostAsJsonAsync("/things", new { name = "Widget" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CreatedThing>()).Should().Be(expected);
    }

    [Fact]
    public async Task MapCommandEndpoint_CommandWithoutResult_Returns200WithEmptyJsonObject()
    {
        // Arrange
        _commands.Setup(c => c.DispatchAsync(It.IsAny<Command>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Unit.Default);

        // Act
        var response = await _http.PostAsJsonAsync("/void", new { });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("{}");
    }

    [Fact]
    public async Task MapCommandEndpoint_CommandWithMalformedJson_Returns400()
    {
        // Arrange
        using var body = new StringContent("{not-json", Encoding.UTF8, "application/json");

        // Act
        var response = await _http.PostAsync("/things", body);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    public static TheoryData<Exception, HttpStatusCode, string, string?> FailureCases => new()
    {
        { new UnauthorizedAccessException("denied"), HttpStatusCode.Forbidden, "forbidden", null },
        { new ResourceNotFoundException("missing"), HttpStatusCode.NotFound, "not-found", null },
        { new MessageRefusedException("thing.taken", "already exists"), HttpStatusCode.Conflict, "refused", "thing.taken" },
        { new ConcurrencyConflictException("changed"), HttpStatusCode.Conflict, "refused", ConcurrencyConflictException.Code },
        { new OutdatedVersionException("stale"), HttpStatusCode.Conflict, "refused", ConcurrencyConflictException.Code },
        { new InvalidOperationException("unexpected"), HttpStatusCode.InternalServerError, "failed", null }
    };

    [Theory]
    [MemberData(nameof(FailureCases))]
    public async Task MapCommandEndpoint_CommandWithResultFailure_MapsStatusAndProblemDetails(
        Exception failure, HttpStatusCode status, string outcome, string? code)
    {
        // Arrange
        _commands.Setup(c => c.DispatchAsync(It.IsAny<Command<CreatedThing>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, CreatedThing>.Left(failure));

        // Act
        var response = await _http.PostAsJsonAsync("/things", new { name = "Widget" });

        // Assert
        response.StatusCode.Should().Be(status);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("detail").GetString().Should().Be(failure.Message);
        problem.GetProperty("nevoOutcome").GetString().Should().Be(outcome);
        (problem.TryGetProperty("nevoCode", out var member) ? member.GetString() : null).Should().Be(code);
    }

    [Fact]
    public async Task MapCommandEndpoint_CommandWithResult_PropagatesCancellationToken()
    {
        // Arrange
        var entered = new TaskCompletionSource();
        var observedCancel = new TaskCompletionSource<bool>();
        _commands.Setup(c => c.DispatchAsync(It.IsAny<Command<CreatedThing>>(), It.IsAny<CancellationToken>()))
            .Returns<Command<CreatedThing>, CancellationToken>(async (_, token) =>
            {
                entered.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                    return new CreatedThing(Guid.Empty, "never");
                }
                catch (OperationCanceledException)
                {
                    observedCancel.TrySetResult(token.IsCancellationRequested);
                    throw;
                }
            });
        using var cts = new CancellationTokenSource();

        // Act
        var call = _http.PostAsJsonAsync("/things", new { name = "Widget" }, cts.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cts.CancelAsync();

        // Assert
        await ((Func<Task>)(() => call)).Should().ThrowAsync<OperationCanceledException>();
        (await observedCancel.Task.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(FailureCases))]
    public async Task ToHttpResult_PublicExtension_MapsFailureConsistently(
        Exception failure, HttpStatusCode status, string outcome, string? code)
    {
        // Arrange
        _directResult = () => Either<Exception, CreatedThing>.Left(failure);

        // Act
        var response = await _http.GetAsync("/direct");

        // Assert
        response.StatusCode.Should().Be(status);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("detail").GetString().Should().Be(failure.Message);
        problem.GetProperty("nevoOutcome").GetString().Should().Be(outcome);
        (problem.TryGetProperty("nevoCode", out var member) ? member.GetString() : null).Should().Be(code);
    }

    [Fact]
    public async Task ToHttpResult_PublicExtension_MapsRightValueAndUnitTo200Json()
    {
        // Arrange
        var expected = new CreatedThing(Guid.NewGuid(), "Direct");
        _directResult = () => expected;
        _directUnitResult = () => Unit.Default;

        // Act
        var typedResponse = await _http.GetAsync("/direct");
        var unitResponse = await _http.GetAsync("/direct-unit");

        // Assert
        typedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await typedResponse.Content.ReadFromJsonAsync<CreatedThing>()).Should().Be(expected);
        unitResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await unitResponse.Content.ReadAsStringAsync()).Should().Be("{}");
    }
}
