using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Outbox;
using NEvo.Web.Client;
using NEvo.Web.Client.Rest;

namespace NEvo.Messaging.Web.Tests;

/// <summary>What the caller of a command handled in another host gets when the call does not succeed.</summary>
public sealed class RestMessageClientServiceTests : IAsyncLifetime
{
    public record RemoteCommand : Command;

    public record RoundTripCommand(string What) : Command;

    public class RoundTripHandler : ICommandHandler<RoundTripCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(RoundTripCommand command, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            Either<Exception, Unit> result = command.What switch
            {
                "refused" => new MessageRefusedException("room.not-available", "Pokój jest zajęty."),
                "long" => new MessageRefusedException("room.not-available", new string('ż', 100_000)),
                "not-found" => new ResourceNotFoundException("gone"),
                "forbidden" => new UnauthorizedAccessException("no"),
                "failed" => new InvalidOperationException("boom"),
                "unavailable" => new TimeoutException("slow"),
                _ => Unit.Default
            };
            return Task.FromResult(result);
        }
    }

    private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Func<Task<IResult>> _respond = () => Task.FromResult(Results.Ok(new { }));
    private Func<Task<IResult>> _token = () => Task.FromResult(Results.Json(new { access_token = "t" }));
    private int _calls;
    private WebApplication _receiver = null!;

    private Uri Receiver => new(_receiver.Urls.First());

    public async Task InitializeAsync()
    {
        _receiver = Build();
        _receiver.MapMethods("/dispatch", [HttpMethods.Get, HttpMethods.Post], () =>
        {
            Interlocked.Increment(ref _calls);
            return _respond();
        });
        _receiver.MapPost("/token", () => _token());
        await _receiver.StartAsync();
    }

    public async Task DisposeAsync()
    {
        _answer.TrySetResult();
        await _receiver.DisposeAsync();
    }

    [Theory]
    [InlineData(200, "")]
    [InlineData(202, "not json")]
    public async Task SuccessStatus_IsHandled_WhateverTheBodyIs(int status, string body)
    {
        _respond = () => Task.FromResult(Results.Content(body, "text/plain", Encoding.UTF8, status));

        (await Dispatch(Receiver)).IsRight.Should().BeTrue();
    }

    [Theory]
    [InlineData("refused", "Pokój jest zajęty.")]
    [InlineData("not-found", "gone")]
    public async Task NevoReceiver_GivesTheSameFailureAsInProcess(string what, string message)
    {
        var error = Left(await RoundTrip(what));

        error.Message.Should().Be(message);
        if (what == "refused")
        {
            error.Should().BeOfType<MessageRefusedException>().Which.Code.Should().Be("room.not-available");
        }
        else
        {
            error.Should().BeOfType<ResourceNotFoundException>();
        }
    }

    [Fact]
    public async Task NevoReceiver_RefusalWithALongMessage_IsStillARefusal()
    {
        var error = Left(await RoundTrip("long"));

        error.Should().BeOfType<MessageRefusedException>().Which.Code.Should().Be("room.not-available");
        error.Message.Should().NotBeEmpty().And.Match(message => message.All(c => c == 'ż'));
    }

    [Theory]
    [InlineData("forbidden", HttpStatusCode.Forbidden)]
    [InlineData("failed", HttpStatusCode.InternalServerError)]
    public async Task NevoReceiver_ForbiddenAndFailed_GiveTheResponse(string what, HttpStatusCode status)
    {
        var response = Left(await RoundTrip(what)).Should().BeOfType<HttpResponseException>().Which;

        response.StatusCode.Should().Be(status);
        response.Body.Should().Contain($"\"nevoOutcome\":\"{what}\"");
    }

    [Fact]
    public async Task NevoReceiver_Unavailable_IsReached()
    {
        var error = Left(await RoundTrip("unavailable")).Should().BeOfType<MessageReceiverUnavailableException>().Which;

        error.Reached.Should().BeTrue();
        error.Receiver.Should().Be("receiver");
        error.InnerException.Should().BeOfType<HttpResponseException>();
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(307)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(405)]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task AnswerOfSomethingOnTheWay_IsNotReached(int status)
    {
        _respond = () => Task.FromResult(status < 400 ? Redirect(status) : Results.Problem(detail: "the reason", statusCode: status));

        await AssertUnavailable(Dispatch(Receiver), reached: false, status);
        _calls.Should().Be(1, "a redirect is not followed");
    }

    [Theory]
    [InlineData(500)]
    [InlineData(501)]
    [InlineData(505)]
    public async Task ServerErrorWithoutOutcome_IsReached(int status)
    {
        _respond = () => Task.FromResult(Results.Content("<html>", "text/html", Encoding.UTF8, status));

        await AssertUnavailable(Dispatch(Receiver), reached: true, status);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(409)]
    [InlineData(413)]
    [InlineData(415)]
    public async Task OtherClientErrorWithoutOutcome_IsNotAccepted(int status)
    {
        _respond = () => Task.FromResult(Results.Problem(detail: "the reason", statusCode: status));

        var response = Left(await Dispatch(Receiver)).Should().BeOfType<HttpResponseException>().Which;

        response.StatusCode.Should().Be((HttpStatusCode)status);
        response.Body.Should().Contain("the reason");
    }

    [Fact]
    public async Task ResponseBody_IsKeptUpTo32Kilobytes()
    {
        // One byte and then characters of two bytes, so that the limit cuts one of them.
        _respond = () => Task.FromResult(Results.Content("a" + new string('ż', 40_000), "text/plain", Encoding.UTF8, 400));

        var response = Left(await Dispatch(Receiver)).Should().BeOfType<HttpResponseException>().Which;

        response.Body.Should().Be("a" + new string('ż', (32 * 1024 / 2) - 1));
    }

    [Fact]
    public async Task ClosedPort_IsNotReached()
    {
        var error = await AssertUnavailable(Dispatch(ClosedAddress()), reached: false);

        error.InnerException.Should().BeOfType<HttpRequestException>().Which.InnerException.Should().BeOfType<SocketException>();
    }

    [Fact]
    public async Task TimeLimitOfTheClient_IsReached_AndIsNotACancellation()
    {
        Hang();
        using var cancellation = new CancellationTokenSource();

        var error = await AssertUnavailable(
            Dispatch(Receiver, client => client.Timeout = TimeSpan.FromMilliseconds(200), cancellationToken: cancellation.Token), reached: true);

        error.InnerException.Should().BeOfType<TaskCanceledException>();
    }

    [Fact]
    public async Task CancelledCall_GivesOperationCanceledException()
    {
        Hang();
        using var cancellation = new CancellationTokenSource();

        var call = Dispatch(Receiver, cancellationToken: cancellation.Token);
        await _arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cancellation.CancelAsync();

        Left(await call).Should().BeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public async Task Resilience_ClosedPort_IsNotReached()
        => await AssertUnavailable(Dispatch(ClosedAddress(), resilience: Fast), reached: false);

    [Fact]
    public async Task Resilience_OpenCircuit_IsReached()
    {
        await using var caller = Caller(ClosedAddress(), resilience: options =>
        {
            Fast(options);
            options.CircuitBreaker.MinimumThroughput = 2;
            options.CircuitBreaker.FailureRatio = 0.1;
        });

        await Send(caller, new RemoteCommand());
        var error = await AssertUnavailable(Send(caller, new RemoteCommand()), reached: true);

        error.InnerException!.GetType().Name.Should().Be("BrokenCircuitException");
    }

    [Theory]
    [InlineData(200, 10_000)]
    [InlineData(1_000, 300)]
    public async Task Resilience_TimeLimits_AreReached(int perTry, int total)
    {
        Hang();

        var error = await AssertUnavailable(Dispatch(Receiver, resilience: options =>
        {
            Fast(options);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(Math.Min(perTry, total));
            options.TotalRequestTimeout.Timeout = TimeSpan.FromMilliseconds(total);
        }), reached: true);

        error.InnerException!.GetType().Name.Should().Be("TimeoutRejectedException");
    }

    [Fact]
    public async Task Token_IsObtained_AndTheMessageIsSent()
    {
        (await Dispatch(Receiver, tokenEndpoint: new Uri(Receiver, "token"))).IsRight.Should().BeTrue();

        _calls.Should().Be(1);
    }

    [Theory]
    [InlineData("down")]
    [InlineData("invalid_client")]
    [InlineData("no token")]
    [InlineData("slow")]
    public async Task NoToken_IsNotReached_AndTheReceiverGetsNoCall(string problem)
    {
        _token = problem switch
        {
            "invalid_client" => () => Task.FromResult(Results.Json(new { error = "invalid_client" }, statusCode: 400)),
            "no token" => () => Task.FromResult(Results.Json(new { })),
            _ => async () =>
            {
                await _answer.Task;
                return Results.Ok();
            }
        };
        var endpoint = problem == "down" ? ClosedAddress() : new Uri(Receiver, "token");

        var error = await AssertUnavailable(Dispatch(Receiver, tokenEndpoint: endpoint), reached: false);

        var notSent = error.InnerException.Should().BeOfType<HttpRequestException>().Which;
        notSent.StatusCode.Should().BeNull();
        notSent.InnerException.Should().NotBeNull();
        _calls.Should().Be(0);
    }

    [Fact]
    public async Task CancellationWhileGettingAToken_StaysACancellation()
    {
        using var cancellation = new CancellationTokenSource();
        _token = async () =>
        {
            await cancellation.CancelAsync();
            return Results.Json(new { error = "invalid_client" }, statusCode: 400);
        };

        var result = await Dispatch(Receiver, tokenEndpoint: new Uri(Receiver, "token"), cancellationToken: cancellation.Token);

        Left(result).Should().BeAssignableTo<OperationCanceledException>();
        _calls.Should().Be(0);
    }

    [Fact]
    public async Task RestClient_PassesTheTokenOn()
    {
        Hang();
        await using var caller = Caller(Receiver);
        using var cancellation = new CancellationTokenSource();
        var client = new Client(caller.GetRequiredService<IHttpClientServiceFactory>(),
            Options.Create(new HttpClientServiceConfiguration { Name = "receiver" }));

        var calls = new[] { client.Get(cancellation.Token), client.Post(cancellation.Token), client.PostBody(cancellation.Token) };
        await _arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cancellation.CancelAsync();

        foreach (var call in calls)
        {
            (await call.WaitAsync(TimeSpan.FromSeconds(30))).Match(Right: _ => null!, Left: error => error)
                .Should().BeAssignableTo<OperationCanceledException>();
        }
    }

    private sealed class Client(IHttpClientServiceFactory factory, IOptions<HttpClientServiceConfiguration> options)
        : RestClientServiceBase(factory, options)
    {
        public Task<Either<Exception, object>> Get(CancellationToken token) => GetAsync<object>("/dispatch", null, token);

        public Task<Either<Exception, object>> Post(CancellationToken token) => PostAsync<object>("/dispatch", null, token);

        public Task<Either<Exception, object>> PostBody(CancellationToken token) => PostAsync<object, object>("/dispatch", new { }, null, token);
    }

    private void Hang() => _respond = async () =>
    {
        _arrived.TrySetResult();
        await _answer.Task;
        return Results.Ok(new { });
    };

    private static IResult Redirect(int status)
        => status == 307 ? Results.Redirect("/dispatch", preserveMethod: true) : new RedirectWith(status);

    private sealed class RedirectWith(int status) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = status;
            httpContext.Response.Headers.Location = "/dispatch";
            return Task.CompletedTask;
        }
    }

    private static void Fast(HttpStandardResilienceOptions options)
    {
        options.Retry.MaxRetryAttempts = 1;
        options.Retry.Delay = TimeSpan.FromMilliseconds(10);
    }

    private static async Task<Either<Exception, Unit>> RoundTrip(string what)
    {
        var app = Build(services =>
        {
            services.AddMessages();
            services.AddCommands();
            services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(RoundTripHandler)));
        });
        await using (app)
        {
            app.MapMessagesEndpoints("");
            await app.StartAsync();
            await using var caller = Caller(new Uri(app.Urls.First()));

            return await Send(caller, new RoundTripCommand(what));
        }
    }

    private static WebApplication Build(Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        configure?.Invoke(builder.Services);
        return builder.Build();
    }

    private static async Task<Either<Exception, Unit>> Dispatch(
        Uri address,
        Action<HttpClient>? client = null,
        Action<HttpStandardResilienceOptions>? resilience = null,
        Uri? tokenEndpoint = null,
        CancellationToken cancellationToken = default)
    {
        await using var caller = Caller(address, client, resilience, tokenEndpoint);
        return await Send(caller, new RemoteCommand(), cancellationToken);
    }

    private static ServiceProvider Caller(
        Uri address,
        Action<HttpClient>? client = null,
        Action<HttpStandardResilienceOptions>? resilience = null,
        Uri? tokenEndpoint = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMessages();
        services.AddCommands();
        if (resilience is not null)
        {
            // As ServiceDefaults adds it.
            services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());
            services.ConfigureAll(resilience);
        }

        ServiceProvider? provider = null;
        services.AddRestMessageDispatcher(c =>
        {
            c.Name = "receiver";
            c.BaseAddress = address;
            if (tokenEndpoint is not null)
            {
                c.AuthenticationStrategy = new TokenFrom(() => provider!.GetRequiredService<IHttpClientServiceFactory>(), tokenEndpoint);
            }
        }, typeof(RemoteCommand), typeof(RoundTripCommand));
        if (client is not null)
        {
            services.AddHttpClient("receiver", client);
        }

        // The token client has its own time limit, as the one of the message does not cover it.
        services.AddHttpClient("token", c => c.Timeout = TimeSpan.FromSeconds(2));

        return provider = services.BuildServiceProvider();
    }

    private sealed class TokenFrom(Func<IHttpClientServiceFactory> factory, Uri endpoint) : IAuthenticationStrategy
    {
        public Task<Either<Exception, HttpClient>> AuthenticateHttpClientAsync(HttpClient client)
            => new OAuthAuthenticationStrategy(factory(), Options.Create(new HttpClientServiceConfiguration { Name = "token" }),
                endpoint.ToString(), "client", "secret").AuthenticateHttpClientAsync(client);
    }

    private static async Task<Either<Exception, Unit>> Send<TCommand>(IServiceProvider provider, TCommand command, CancellationToken cancellationToken = default)
        where TCommand : Command
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, cancellationToken);
    }

    private static async Task<MessageReceiverUnavailableException> AssertUnavailable(
        Task<Either<Exception, Unit>> call, bool reached, int? status = null)
    {
        var error = Left(await call).Should().BeOfType<MessageReceiverUnavailableException>().Which;

        error.Reached.Should().Be(reached);
        if (status is { } expected)
        {
            error.InnerException.Should().BeOfType<HttpResponseException>().Which.StatusCode.Should().Be((HttpStatusCode)expected);
        }

        return error;
    }

    private static Exception Left(Either<Exception, Unit> result)
        => result.Match(Right: _ => throw new InvalidOperationException("The call succeeded."), Left: ex => ex);

    // A port that was free a moment ago and has no listener.
    private static Uri ClosedAddress()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return new Uri($"http://127.0.0.1:{port}");
    }
}
