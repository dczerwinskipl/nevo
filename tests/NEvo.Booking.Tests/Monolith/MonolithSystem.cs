extern alias Monolith;

using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Booking.Hosting;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam;
using NEvo.Messaging.Cqrs.Commands;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>
/// The monolith as it is composed, started with its <c>embedded-iam</c> launch profile and its own settings files, in the test
/// process. Its database is a SQLite file, or the SQL Server database named; the IAM database is a SQLite file of its own.
/// <para>
/// Without an identity host, the users' tokens are signed with a key of the test in the place of the identity host's, and the
/// bootstrap administrator assigns the roles of the users through IAM. With one, tokens come from it and the test assigns the roles.
/// </para>
/// </summary>
internal sealed class MonolithSystem : WebApplicationFactory<Monolith::Program>, IBookingSystem
{
    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly SqliteTestDatabase _sqlite = new("booking");
    private readonly SqliteTestDatabase _iam = new("booking-iam");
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

    /// <summary>The identity host that issues the tokens; null for tokens of the test.</summary>
    public ExampleIdentityHost? Identity { get; init; }

    public string EnvironmentName { get; init; } = Environments.Development;

    public string UiPath { get; init; } = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    /// <summary>A second host on the same database is given the clock of the first.</summary>
    public TestClock Clock { get; init; } = new();

    public SaveProbe Saves { get; } = new();

    /// <summary>The tables of the SQLite database of the modules.</summary>
    public List<string> SqliteTables() => _sqlite.Tables();

    /// <summary>The tables of the IAM database.</summary>
    public List<string> IamTables() => _iam.Tables();

    public HttpClient RoomManagement(User? user) => ClientOf(user).WithClock(Clock);

    public async Task<IReadOnlyList<AuditRecord>> RoomManagementAuditAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var records = await scope.ServiceProvider.GetRequiredService<AuditDbContext>().AuditRecords().ToListAsync();
        return records.OrderBy(r => r.RecordedAt).ToList();
    }

    public HttpClient Availability(User? user) => ClientOf(user);

    public HttpClient Reservations(User? user) => ClientOf(user).WithClock(Clock);

    // One host has one log.
    public Task<IReadOnlyList<AuditRecord>> AvailabilityAuditAsync() => RoomManagementAuditAsync();

    public HttpClient ClientOf(User? user) => ClientWith(user is null ? null : Token(Module.RoomManagement, user));

    public HttpClient ClientWith(string? token)
    {
        var client = CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public HttpClient Client(Module module, string? token) => ClientWith(token);

    public string Token(Module module, User user) => TokenWithClaimedRoles(user.Name);

    /// <summary>As <see cref="Token"/>, with role claims, which embedded IAM does not read.</summary>
    public string TokenWithClaimedRoles(string subject, params string[] roles) =>
        UserJwts.Sign(_signingKey, ExampleIdentityHost.Issuer, subject, roles, ExampleIdentityHost.Audience);

    public (string Issuer, string Audience) Trusted(Module module) => (ExampleIdentityHost.Issuer, ExampleIdentityHost.Audience);

    public IServiceProvider ServicesOf(Module module) => Services;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in ExampleRepository.BookingLaunchProfile("NEvo.Booking.Monolith", "embedded-iam"))
            builder.UseSetting(key, value);
        builder.UseEnvironment(EnvironmentName);
        builder.UseSetting("Ui:Path", UiPath);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.UseSetting("ConnectionStrings:BookingSql", _sqlServer ?? "Server=unused;Database=unused");
        builder.UseSetting("ConnectionStrings:BookingIam", _iam.ConnectionString); // a file of this test; the host migrates it itself

        builder.ConfigureTestServices(services =>
        {
            TestBookingDatabase.Use(services, _sqlServer is null ? _sqlite : null, _interceptors);
            services.AddSingleton<TimeProvider>(Clock);
            // A test process starts many hosts, each with its own EF service provider.
            var iam = (Monolith::NEvo.Booking.Monolith.Iam.IamDatabase)services
                .Single(d => d.ServiceType == typeof(Monolith::NEvo.Booking.Monolith.Iam.IamDatabase)).ImplementationInstance!;
            iam.Additionally = options => options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
            services.PostConfigure<JwtBearerOptions>(BookingBearerAuthentication.IdentityScheme, options =>
            {
                if (Identity is not null)
                {
                    options.BackchannelHttpHandler = Identity.Handler();
                    options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                        options.MetadataAddress,
                        new OpenIdConnectConfigurationRetriever(),
                        new HttpDocumentRetriever(new HttpClient(Identity.Handler())));
                }
                else
                {
                    options.ConfigurationManager = null;
                    options.TokenValidationParameters.ValidIssuer = ExampleIdentityHost.Issuer;
                    options.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(_signingKey);
                }
            });
            _services?.Invoke(services);
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        if (Identity is null)
            AssignRolesAsync(host.Services).GetAwaiter().GetResult();
        return host;
    }

    // As the administrator of the launch profile, who holds the business permissions to hand on.
    private async Task AssignRolesAsync(IServiceProvider services)
    {
        foreach (var user in _users.Where(u => u.Role is not null))
            await AssignRoleAsync(services, user);
    }

    // A method of its own, so that the message context of one scope is not current in the next (F8).
    private static async Task AssignRoleAsync(IServiceProvider services, User user)
    {
        var administrator = ExecutionIdentity.For(new Principal(PrincipalKind.User, "admin"), new ClaimsPrincipal(new ClaimsIdentity("test")));
        await using var scope = services.CreateAsyncScope();
        using var frame = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(administrator);
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(
            new AssignRole(new SubjectRef("user", user.Name), user.Role!, ScopeOf(user), null), CancellationToken.None);
        result.IfLeft(error => throw new InvalidOperationException($"{user.Name} did not get the role {user.Role}.", error));
    }

    private static ScopeDto ScopeOf(User user) => user.Hotels.Length == 0
        ? ScopeDto.None
        : new ScopeDto(new Dictionary<string, ScopeValueDto> { ["hotel"] = ScopeValueDto.Of([.. user.Hotels.Select(h => h.ToString())]) });

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await DisposeAsync();
        _sqlite.Dispose();
        _iam.Dispose();
    }
}
