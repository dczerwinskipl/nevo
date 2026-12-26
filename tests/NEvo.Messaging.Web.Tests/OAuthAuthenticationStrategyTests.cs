using System.Net;
using System.Text;
using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.Options;
using NEvo.Web.Client;

namespace NEvo.Messaging.Web.Tests;

/// <summary>How long <see cref="OAuthAuthenticationStrategy"/> of <c>NEvo.Web</c> keeps a token.</summary>
public class OAuthAuthenticationStrategyTests
{
    private readonly TokenEndpoint _endpoint = new();
    private readonly ManualTime _time = new();
    private readonly OAuthAuthenticationStrategy _strategy;

    public OAuthAuthenticationStrategyTests()
        => _strategy = new(_endpoint, Options.Create(new HttpClientServiceConfiguration()), "http://identity/token", "client", "secret")
        {
            TimeProvider = _time
        };

    [Theory]
    [InlineData("1800", 1740)]
    [InlineData("\"1800\"", 1740)]
    [InlineData("120", 60)]
    [InlineData("90", 45)]
    public async Task AToken_IsKept_UntilShortlyBeforeItExpires(string expiresIn, int keptSeconds)
    {
        _endpoint.ExpiresIn = expiresIn;

        (await TokenAsync()).Should().Be("token-1");
        _time.Advance(TimeSpan.FromSeconds(keptSeconds - 1));
        (await TokenAsync()).Should().Be("token-1");
        _time.Advance(TimeSpan.FromSeconds(1));
        (await TokenAsync()).Should().Be("token-2");
        (await TokenAsync()).Should().Be("token-2");

        _endpoint.Requests.Should().Be(2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("\"soon\"")]
    public async Task AToken_WithoutAUsableLifetime_IsNotKept(string? expiresIn)
    {
        _endpoint.ExpiresIn = expiresIn;

        (await TokenAsync()).Should().Be("token-1");
        (await TokenAsync()).Should().Be("token-2");
    }

    [Fact]
    public async Task CallersAtTheSameMoment_ShareOneRequest()
    {
        _endpoint.Hold();

        var callers = Enumerable.Range(0, 20).Select(_ => TokenAsync()).ToList();
        _endpoint.Release();

        (await Task.WhenAll(callers)).Should().AllBe("token-1");
        _endpoint.Requests.Should().Be(1);
    }

    [Fact]
    public async Task CallersAtTheSameMoment_ShareAnError_AndTheNextCallAsksAgain()
    {
        _endpoint.Status = HttpStatusCode.ServiceUnavailable;
        _endpoint.Hold();

        var callers = Enumerable.Range(0, 20).Select(_ => _strategy.AuthenticateHttpClientAsync(new HttpClient())).ToList();
        _endpoint.Release();

        var results = await Task.WhenAll(callers);
        results.Should().OnlyContain(result => result.IsLeft);
        _endpoint.Requests.Should().Be(1);

        _endpoint.Status = HttpStatusCode.OK;
        (await TokenAsync()).Should().Be("token-2");
    }

    private async Task<string?> TokenAsync()
        => (await _strategy.AuthenticateHttpClientAsync(new HttpClient())).Match(
            Right: client => client.DefaultRequestHeaders.Authorization?.Parameter,
            Left: error => throw error);

    private sealed class ManualTime : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public void Advance(TimeSpan by) => _now += by.Ticks;
    }

    /// <summary>A token endpoint that numbers its tokens and can hold its answers back.</summary>
    private sealed class TokenEndpoint : HttpMessageHandler, IHttpClientServiceFactory
    {
        private TaskCompletionSource? _held;
        private int _requests;

        public int Requests => _requests;

        /// <summary>The JSON of <c>expires_in</c>; null leaves it out.</summary>
        public string? ExpiresIn { get; set; } = "1800";

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public void Hold() => _held = new();

        public void Release() => _held!.SetResult();

        public Task<Either<Exception, HttpClient>> CreateClientAsync(string name)
            => Task.FromResult<Either<Exception, HttpClient>>(new HttpClient(this, disposeHandler: false));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var number = Interlocked.Increment(ref _requests);
            if (_held is not null)
            {
                await _held.Task;
            }

            var lifetime = ExpiresIn is null ? "" : $",\"expires_in\":{ExpiresIn}";
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent($"{{\"access_token\":\"token-{number}\"{lifetime}}}", Encoding.UTF8, "application/json")
            };
        }
    }
}
