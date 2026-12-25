using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Cqrs.Commands;

namespace NEvo.Messaging.Web.Tests;

/// <summary>
/// What the caller of a command handled in another host gets today when the call does not succeed. Every test here changes on
/// purpose (F11 and the ignored cancellation token): the later Task changes the expected value.
/// </summary>
public sealed class RestMessageClientServiceTests : IAsyncLifetime
{
    public record RemoteCommand : Command;

    private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Func<Task<IResult>> _respond = () => Task.FromResult(Results.Ok(new { }));
    private WebApplication _receiver = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _receiver = builder.Build();
        _receiver.MapPost("/dispatch", () => _respond());
        await _receiver.StartAsync();
    }

    public async Task DisposeAsync()
    {
        _answer.TrySetResult();
        await _receiver.DisposeAsync();
    }

    // F11: the reason in the problem details is lost.
    [Theory]
    [InlineData(403, "Forbidden")]
    [InlineData(404, "NotFound")]
    [InlineData(500, "InternalServerError")]
    public async Task ProblemResponse_GivesHttpRequestException_WithTheStatusNameOnly(int status, string statusName)
    {
        _respond = () => Task.FromResult(Results.Problem(detail: "the reason", statusCode: status));

        var result = await Dispatch(new Uri(_receiver.Urls.First()));

        Left(result).Should().BeOfType<HttpRequestException>()
            .Which.Message.Should().Be($"Server returned error code: {statusName}");
    }

    // F11: a missing answer looks like a failed one.
    [Fact]
    public async Task ClosedPort_GivesHttpRequestException()
    {
        var result = await Dispatch(ClosedAddress());

        Left(result).Should().BeOfType<HttpRequestException>()
            .Which.InnerException.Should().BeOfType<SocketException>();
    }

    // F11: the time limit of the HTTP client looks like a cancellation.
    [Fact]
    public async Task TimeLimit_GivesTaskCanceledException()
    {
        _respond = async () =>
        {
            await _answer.Task;
            return Results.Ok(new { });
        };

        var result = await Dispatch(new Uri(_receiver.Urls.First()), timeout: TimeSpan.FromMilliseconds(200));

        Left(result).Should().BeOfType<TaskCanceledException>()
            .Which.InnerException.Should().BeOfType<TimeoutException>();
    }

    // Ignored cancellation: the call goes on and succeeds after the caller has cancelled it.
    [Fact]
    public async Task CancellationToken_IsIgnored()
    {
        _respond = async () =>
        {
            _arrived.SetResult();
            await _answer.Task;
            return Results.Ok(new { });
        };
        using var cancellation = new CancellationTokenSource();

        var call = Dispatch(new Uri(_receiver.Urls.First()), cancellationToken: cancellation.Token);
        await _arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cancellation.CancelAsync();
        _answer.SetResult();

        (await call).IsRight.Should().BeTrue();
    }

    private static async Task<Either<Exception, Unit>> Dispatch(Uri address, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMessages();
        services.AddCommands();
        services.AddRestMessageDispatcher(c =>
        {
            c.Name = "receiver";
            c.BaseAddress = address;
        }, typeof(RemoteCommand));
        if (timeout is { } limit)
        {
            services.AddHttpClient("receiver", client => client.Timeout = limit);
        }

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(new RemoteCommand(), cancellationToken);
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
