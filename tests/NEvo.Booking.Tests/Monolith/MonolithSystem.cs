extern alias Monolith;

using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Audit.EntityFramework;
using NEvo.Booking.Hosting;
using NEvo.Booking.Tests.Scenarios;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>
/// The monolith as it is composed, with its own settings files, in the test process. Its database is a SQLite file, or the SQL
/// Server database named. Users get their roles through the <c>local-roles</c> configuration and tokens as <c>dotnet user-jwts</c>
/// issues them.
/// </summary>
internal sealed class MonolithSystem : WebApplicationFactory<Monolith::Program>, IBookingSystem
{
    private const string Audience = "http://localhost:7210";   // ValidAudiences of appsettings.Development.json

    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly SqliteTestDatabase _sqlite = new("booking");
    private readonly IReadOnlyList<User> _users;
    private readonly string? _sqlServer;
    private readonly Action<IServiceCollection>? _services;
    private readonly IInterceptor[] _interceptors;

    public MonolithSystem(
        IReadOnlyList<User> users, string? sqlServer = null, Action<IServiceCollection>? services = null, params IInterceptor[] interceptors)
    {
        _users = users;
        _sqlServer = sqlServer;
        _services = services;
        _interceptors = [.. interceptors, Saves];
    }

    public TestClock Clock { get; } = new();

    public SaveProbe Saves { get; } = new();

    /// <summary>The tables of the SQLite database.</summary>
    public List<string> SqliteTables() => _sqlite.Tables();

    public HttpClient RoomManagement(User? user) => ClientOf(user);

    public async Task<IReadOnlyList<AuditRecord>> RoomManagementAuditAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var records = await scope.ServiceProvider.GetRequiredService<AuditDbContext>().AuditRecords().ToListAsync();
        return records.OrderBy(r => r.RecordedAt).ToList();
    }

    public HttpClient Availability(User? user) => ClientOf(user);

    public HttpClient Reservations(User? user) => ClientOf(user);

    // One host has one log.
    public Task<IReadOnlyList<AuditRecord>> AvailabilityAuditAsync() => RoomManagementAuditAsync();

    public HttpClient ClientOf(User? user)
    {
        var client = CreateClient();
        if (user is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", UserJwts.Sign(_signingKey, UserJwts.Issuer, user.Name, [], Audience));
        }

        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.UseSetting("ConnectionStrings:BookingSql", _sqlServer ?? "Server=unused;Database=unused");
        builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Issuer", UserJwts.Issuer);
        builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Value", Convert.ToBase64String(_signingKey));
        builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Length", "32");

        var index = 0;
        foreach (var user in _users.Where(u => u.Role is not null))
        {
            var assignment = $"Authorization:LocalRoles:Assignments:{index++}";
            builder.UseSetting($"{assignment}:Principal", $"user:{user.Name}");
            builder.UseSetting($"{assignment}:Role", user.Role);
            for (var i = 0; i < user.Hotels.Length; i++)
                builder.UseSetting($"{assignment}:Scope:hotel:{i}", user.Hotels[i].ToString());
        }

        builder.ConfigureTestServices(services =>
        {
            TestBookingDatabase.Use(services, _sqlServer is null ? _sqlite : null, _interceptors);
            services.AddSingleton<TimeProvider>(Clock);
            _services?.Invoke(services);
        });
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await DisposeAsync();
        _sqlite.Dispose();
    }
}
