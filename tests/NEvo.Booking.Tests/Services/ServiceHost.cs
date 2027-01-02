using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Outbox;

namespace NEvo.Booking.Tests.Services;

/// <summary>
/// One service as it is composed, with its own settings files, listening on a real port. It validates tokens with the keys of the
/// identity host in the test process, and also accepts the users' tokens of the tests, as <c>dotnet user-jwts</c> issues them.
/// </summary>
internal sealed class ServiceHost<TProgram> : WebApplicationFactory<TProgram> where TProgram : class
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly ServiceSettings _settings;

    public ServiceHost(ServiceSettings settings)
    {
        _settings = settings;
        UseKestrel(settings.Port);
        StartServer();
    }

    public HttpClient Client(string? token)
    {
        var client = new HttpClient { BaseAddress = _settings.Address };
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var profile = ExampleRepository.BookingLaunchProfile(typeof(TProgram).Assembly.GetName().Name!, _settings.Mode);
        foreach (var (key, value) in profile)
            builder.UseSetting(key, value);
        builder.UseEnvironment(_settings.Environment ?? profile["ASPNETCORE_ENVIRONMENT"]);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        foreach (var (key, value) in _settings.Values)
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(services =>
        {
            TestBookingDatabase.Use(services, _settings.Sqlite, _settings.Interceptors);
            if (_settings.Clock is { } clock)
                services.AddSingleton(clock);
            services.Configure<JwtBearerOptions>(
                BookingBearerAuthentication.IdentityScheme, o => o.BackchannelHttpHandler = _settings.Identity.Handler());
            if (_settings.TokensFromTheIdentityHost)
                services.AddHttpClient(BookingServiceCalls.TokenClient).ConfigurePrimaryHttpMessageHandler(_settings.Identity.Handler);
            // The tests do not wait as long as a deployment does.
            services.Configure<OutboxDeliveryOptions>(o =>
            {
                o.PollInterval = TimeSpan.FromMilliseconds(50);
                o.MaxPause = TimeSpan.FromMilliseconds(500);
            });
            // A loaded test machine can need more for a token or a call than a deployment allows. These run every time a client is
            // created, so a test of a limit can turn it on after it has prepared its data.
            services.AddHttpClient(BookingServiceCalls.TokenClient, client =>
            {
                if (!_settings.ProductTokenLimit)
                    client.Timeout = Patience;
            });
            foreach (var service in new[] { "availability", "rooms" })
            {
                services.AddHttpClient(service, client =>
                {
                    if (!_settings.ProductCallLimits)
                        client.Timeout = Patience;
                });
            }

            _settings.Services?.Invoke(services);
        });
    }
}

/// <summary>What a test sets for one service. It outlives the host, so that the service can be started again.</summary>
internal sealed class ServiceSettings(ExampleIdentityHost identity)
{
    public ExampleIdentityHost Identity { get; } = identity;

    /// <summary>The launch profile the service is started with.</summary>
    public string Mode { get; init; } = BookingRoleSources.LocalRoles;

    /// <summary>Null for the environment of the launch profile.</summary>
    public string? Environment { get; init; }

    public int Port { get; } = FreePort();

    // The address the server listens on: "localhost" would first try IPv6, which costs seconds per connection on Windows.
    public Uri Address => new($"http://127.0.0.1:{Port}/");

    /// <summary>Null when the configuration names a SQL Server database.</summary>
    public SqliteTestDatabase? Sqlite { get; set; }

    public Dictionary<string, string?> Values { get; } = [];

    public bool TokensFromTheIdentityHost { get; set; } = true;

    public Action<IServiceCollection>? Services { get; set; }

    /// <summary>True when the request for a token ends after the time the service gives it, not after that of the tests.</summary>
    public bool ProductTokenLimit { get; set; }

    /// <summary>True when the calls to other services end after the time the service gives them, not after that of the tests.</summary>
    public bool ProductCallLimits { get; set; }

    /// <summary>Null for the clock of the machine.</summary>
    public TimeProvider? Clock { get; set; }

    public IInterceptor[] Interceptors { get; set; } = [];

    // Below the ranges from which the system takes ports for outgoing connections (Windows from 49152, Linux from 32768), so
    // that none of those takes the port before the service listens on it, or while the service is stopped. Each port is given
    // out once in a test process.
    private static int _lastPort = Random.Shared.Next(20_000, 30_000);

    private static int FreePort()
    {
        while (true)
        {
            var port = Interlocked.Increment(ref _lastPort);
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
                // Taken by another program.
            }
        }
    }
}
