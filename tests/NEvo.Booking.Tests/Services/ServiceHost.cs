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
        builder.UseEnvironment(profile["ASPNETCORE_ENVIRONMENT"]);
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

    public int Port { get; } = FreePort();

    // The address the server listens on: "localhost" would first try IPv6, which costs seconds per connection on Windows.
    public Uri Address => new($"http://127.0.0.1:{Port}/");

    /// <summary>Null when the configuration names a SQL Server database.</summary>
    public SqliteTestDatabase? Sqlite { get; init; }

    public Dictionary<string, string?> Values { get; } = [];

    public bool TokensFromTheIdentityHost { get; set; } = true;

    public Action<IServiceCollection>? Services { get; set; }

    /// <summary>Null for the clock of the machine.</summary>
    public TimeProvider? Clock { get; set; }

    public IInterceptor[] Interceptors { get; set; } = [];

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
