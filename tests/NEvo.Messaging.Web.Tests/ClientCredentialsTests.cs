using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Web.Client;

namespace NEvo.Messaging.Web.Tests;

public sealed class ClientCredentialsTests
{
    [Fact]
    public async Task CreateClient_WhenOptionsConfigureOAuthWithSameClient_HangsOnFirstCall()
    {
        // Arrange
        var tokenHandler = new FakeTokenHandler();
        var services = new ServiceCollection();
        services.AddHttpClientServices(opts =>
        {
            opts.Name = "availability";
            opts.BaseAddress = new Uri("http://availability.test/");
        }, out _);
        services.AddHttpClient("availability").ConfigurePrimaryHttpMessageHandler(() => tokenHandler);
        services.AddOptions<HttpClientServiceConfiguration>("availability")
            .PostConfigure<IServiceProvider>((opts, sp) =>
                opts.AuthenticationStrategy = new OAuthAuthenticationStrategy(
                    sp.GetRequiredService<IHttpClientServiceFactory>(),
                    Options.Create(new HttpClientServiceConfiguration { Name = "availability" }),
                    "http://identity.test/connect/token", "client", "secret"));

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientServiceFactory>();

        // Act
        var act = () => factory.CreateClientAsync("availability").WaitAsync(TimeSpan.FromMilliseconds(300));

        // Assert
        await act.Should().ThrowAsync<TimeoutException>();
    }

    [Fact]
    public async Task AddClientCredentials_OnFirstSend_AuthenticatesWithoutHanging()
    {
        // Arrange
        var tokenHandler = new FakeTokenHandler();
        var services = new ServiceCollection();
        services.AddHttpClientServices(opts =>
        {
            opts.Name = "availability";
            opts.BaseAddress = new Uri("http://availability.test/");
        }, out _);
        services.AddHttpClient(ClientCredentialsOptions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => tokenHandler);
        services.AddClientCredentials("availability", options =>
        {
            options.TokenEndpoint = "http://identity.test/connect/token";
            options.ClientId = "reservations";
            options.ClientSecret = "top-secret";
        });

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientServiceFactory>();

        // Act
        var result = await factory.CreateClientAsync("availability").WaitAsync(TimeSpan.FromSeconds(2));

        // Assert
        result.IsRight.Should().BeTrue();
        var client = result.Match(Right: c => c, Left: ex => throw ex);
        client.DefaultRequestHeaders.Authorization.Should().Be(new AuthenticationHeaderValue("Bearer", "token-1"));
        tokenHandler.Requests.Should().Be(1);
        tokenHandler.LastBody.Should().Contain("grant_type=client_credentials")
            .And.Contain("client_id=reservations")
            .And.Contain("client_secret=top-secret");
    }

    [Fact]
    public async Task AddClientCredentials_OnConcurrentFirstSends_RequestsTokenOnceAndCachesIt()
    {
        // Arrange
        var tokenHandler = new FakeTokenHandler();
        tokenHandler.Hold();
        var services = new ServiceCollection();
        services.AddHttpClientServices(opts =>
        {
            opts.Name = "availability";
            opts.BaseAddress = new Uri("http://availability.test/");
        }, out _);
        services.AddHttpClient(ClientCredentialsOptions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => tokenHandler);
        services.AddClientCredentials("availability", options =>
        {
            options.TokenEndpoint = "http://identity.test/connect/token";
            options.ClientId = "reservations";
            options.ClientSecret = "secret";
        });

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientServiceFactory>();

        // Act
        var calls = Enumerable.Range(0, 20).Select(_ => factory.CreateClientAsync("availability")).ToList();
        tokenHandler.Release();
        var results = await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(2));
        var cached = await factory.CreateClientAsync("availability");

        // Assert
        results.Should().OnlyContain(r => r.IsRight);
        results.Select(r => r.Match(Right: c => c.DefaultRequestHeaders.Authorization!.Parameter, Left: ex => throw ex))
            .Should().AllBe("token-1");
        cached.Match(Right: c => c.DefaultRequestHeaders.Authorization!.Parameter, Left: ex => throw ex)
            .Should().Be("token-1");
        tokenHandler.Requests.Should().Be(1);
    }

    [Fact]
    public async Task AddClientCredentials_WhenTokenExpires_RefreshesToken()
    {
        // Arrange
        var tokenHandler = new FakeTokenHandler { ExpiresInSeconds = 120 };
        var clock = new ManualTimeProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddHttpClientServices(opts =>
        {
            opts.Name = "availability";
            opts.BaseAddress = new Uri("http://availability.test/");
        }, out _);
        services.AddHttpClient(ClientCredentialsOptions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => tokenHandler);
        services.AddClientCredentials("availability", options =>
        {
            options.TokenEndpoint = "http://identity.test/connect/token";
            options.ClientId = "reservations";
            options.ClientSecret = "secret";
        });

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientServiceFactory>();

        // Act
        var first = await factory.CreateClientAsync("availability");
        clock.Advance(TimeSpan.FromSeconds(59));
        var beforeRenewal = await factory.CreateClientAsync("availability");
        clock.Advance(TimeSpan.FromSeconds(1));
        var afterRenewal = await factory.CreateClientAsync("availability");

        // Assert
        TokenOf(first).Should().Be("token-1");
        TokenOf(beforeRenewal).Should().Be("token-1");
        TokenOf(afterRenewal).Should().Be("token-2");
        tokenHandler.Requests.Should().Be(2);
    }

    [Fact]
    public async Task AddClientCredentials_WhenTokenEndpointFails_ReturnsLeftAndRetriesNextCall()
    {
        // Arrange
        var tokenHandler = new FakeTokenHandler { Status = HttpStatusCode.ServiceUnavailable };
        var services = new ServiceCollection();
        services.AddHttpClientServices(opts =>
        {
            opts.Name = "availability";
            opts.BaseAddress = new Uri("http://availability.test/");
        }, out _);
        services.AddHttpClient(ClientCredentialsOptions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => tokenHandler);
        services.AddClientCredentials("availability", options =>
        {
            options.TokenEndpoint = "http://identity.test/connect/token";
            options.ClientId = "reservations";
            options.ClientSecret = "secret";
        });

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientServiceFactory>();

        // Act
        var failed = await factory.CreateClientAsync("availability");
        tokenHandler.Status = HttpStatusCode.OK;
        var recovered = await factory.CreateClientAsync("availability");

        // Assert
        failed.IsLeft.Should().BeTrue();
        TokenOf(recovered).Should().Be("token-2");
        tokenHandler.Requests.Should().Be(2);
    }

    [Fact]
    public async Task AddClientCredentials_WhenTokenClientTimeoutIsConfigured_FailsWithinTimeout()
    {
        // Arrange
        var tokenHandler = new FakeTokenHandler { Delay = TimeSpan.FromSeconds(10) };
        var services = new ServiceCollection();
        services.AddHttpClientServices(opts =>
        {
            opts.Name = "availability";
            opts.BaseAddress = new Uri("http://availability.test/");
        }, out _);
        services.AddHttpClient(ClientCredentialsOptions.HttpClientName, client => client.Timeout = TimeSpan.FromMilliseconds(100))
            .ConfigurePrimaryHttpMessageHandler(() => tokenHandler);
        services.AddClientCredentials("availability", options =>
        {
            options.TokenEndpoint = "http://identity.test/connect/token";
            options.ClientId = "reservations";
            options.ClientSecret = "secret";
        });

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientServiceFactory>();

        // Act
        var result = await factory.CreateClientAsync("availability").WaitAsync(TimeSpan.FromSeconds(2));

        // Assert
        result.IsLeft.Should().BeTrue();
        result.IfLeft(error => error.Should().BeOfType<TaskCanceledException>());
    }

    [Fact]
    public async Task AddClientCredentials_WhenManualStrategyIsConfigured_PreservesManualStrategy()
    {
        // Arrange
        var tokenHandler = new FakeTokenHandler();
        var manual = new StaticTokenStrategy("manual-token");
        var services = new ServiceCollection();
        services.AddHttpClientServices(opts =>
        {
            opts.Name = "manual";
            opts.BaseAddress = new Uri("http://manual.test/");
            opts.AuthenticationStrategy = manual;
        }, out _);
        services.AddHttpClientServices(opts =>
        {
            opts.Name = "oauth";
            opts.BaseAddress = new Uri("http://oauth.test/");
        }, out _);
        services.AddHttpClient(ClientCredentialsOptions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => tokenHandler);
        services.AddClientCredentials("manual", options =>
        {
            options.TokenEndpoint = "http://identity.test/connect/token";
            options.ClientId = "ignored";
            options.ClientSecret = "ignored";
        });
        services.AddClientCredentials("oauth", options =>
        {
            options.TokenEndpoint = "http://identity.test/connect/token";
            options.ClientId = "reservations";
            options.ClientSecret = "secret";
        });

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientServiceFactory>();

        // Act
        var manualClient = await factory.CreateClientAsync("manual");
        var oauthClient = await factory.CreateClientAsync("oauth");

        // Assert
        TokenOf(manualClient).Should().Be("manual-token");
        TokenOf(oauthClient).Should().Be("token-1");
        tokenHandler.Requests.Should().Be(1);
    }

    private static string? TokenOf(Either<Exception, HttpClient> result)
        => result.Match(Right: c => c.DefaultRequestHeaders.Authorization?.Parameter, Left: ex => throw ex);

    private sealed class StaticTokenStrategy(string token) : IAuthenticationStrategy
    {
        public Task<Either<Exception, HttpClient>> AuthenticateHttpClientAsync(HttpClient client)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return Task.FromResult<Either<Exception, HttpClient>>(client);
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public void Advance(TimeSpan by) => _now += by.Ticks;
    }

    private sealed class FakeTokenHandler : HttpMessageHandler
    {
        private TaskCompletionSource? _held;
        private int _requests;

        public int Requests => _requests;

        public int ExpiresInSeconds { get; set; } = 1800;

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public TimeSpan Delay { get; set; } = TimeSpan.Zero;

        public string? LastBody { get; private set; }

        public void Hold() => _held = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _held!.SetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var number = Interlocked.Increment(ref _requests);
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

            if (_held is not null)
                await _held.Task.WaitAsync(cancellationToken);
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, cancellationToken);

            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(
                    $$"""{"access_token":"token-{{number}}","expires_in":{{ExpiresInSeconds}}}""",
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }
}
