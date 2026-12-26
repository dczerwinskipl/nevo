using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Iam.Tests;

namespace NEvo.Iam.Web.Tests;

public sealed class ReadReports : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("reports.read", "Read reports");
}

public sealed class ExportReports : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("reports.export", "Export reports");
}

/// <summary>
/// An application hosting <c>MapNevoIam</c> on a loopback Kestrel server over a SQLite file database. The user is named by the
/// <c>X-Sub</c> header; <see cref="Admin"/> is the bootstrap administrator and also holds both business permissions.
/// </summary>
internal sealed class IamWebHost : IAsyncDisposable
{
    public const string Admin = "admin";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-iam-web-{Guid.NewGuid():N}.db");
    private WebApplication? _app;
    private HttpClient? _http;

    public WebApplication App => _app!;

    public StaleRoleInterceptor StaleRole { get; } = new();

    /// <summary>Starts (or restarts on the same database) with the role template <c>accountant</c> granting these permissions.</summary>
    public async Task StartAsync(bool exportInTemplate = false, string? prefix = null)
    {
        await StopAsync();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>("test", null);
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddQueries();
        builder.Services.AddEvents();
        builder.Services.AddTransactionalMessaging();
        builder.Services.AddEntityFrameworkMessageTransactions();
        builder.Services.AddNevoAuthorization(a => a
            .UseNevoIam()
            .AddPermission<ReadReports>()
            .AddPermission<ExportReports>()
            .AddMessageAuthorization()
            .AddHttpIdentity());

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Iam:ApplicationSource"] = "tests",
            ["Iam:Bootstrap:AdministratorSubject"] = $"user:{Admin}",
            ["Iam:Bootstrap:Grants:0"] = "reports.read",
            ["Iam:Bootstrap:Grants:1"] = "reports.export"
        }).Build();
        builder.Services.AddNevoIam(configuration, iam => iam
            .UseDbContext(db => db
                .UseSqlite($"Data Source={_path};Default Timeout=10;Pooling=False")
                .AddInterceptors(new DeferredBegin(), StaleRole)
                .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)))
            .AddRoleTemplate("accountant", "Accountant", r =>
            {
                r.Grants<ReadReports>();
                if (exportInTemplate)
                    r.Grants<ExportReports>();
            }));

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        if (prefix is null)
            _app.MapNevoIam();
        else
            _app.MapNevoIam(prefix);

        await using (var db = await _app.Services.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync())
            await db.Database.EnsureCreatedAsync();

        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    /// <summary>Sends a request as <paramref name="user"/> (null: unauthenticated); a body makes it a JSON POST.</summary>
    public async Task<HttpResponseMessage> SendAsync(string? user, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path);
        if (user is not null)
            request.Headers.Add("X-Sub", user);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _http!.SendAsync(request);
    }

    public async Task<T> GetAsync<T>(string path)
    {
        var response = await SendAsync(Admin, path);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Sends a command as the administrator and requires success.</summary>
    public async Task PostAsync(string path, object body)
    {
        var response = await SendAsync(Admin, path, body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    public Task<SubjectAccessDto> AccessOf(string user) => GetAsync<SubjectAccessDto>($"/iam/access?kind=user&id={user}");

    public Task<List<RoleDto>> Roles() => GetAsync<List<RoleDto>>("/iam/roles");

    /// <summary>The audit records of denials, as written once per failed operation after its final outcome.</summary>
    public async Task<List<AuditEntryDto>> Denials()
        => (await GetAsync<List<AuditEntryDto>>("/iam/audit?take=1000"))
            .Where(a => a.Outcome == "Denied" && a.Source == "FinalOutcome")
            .ToList();

    private async Task StopAsync()
    {
        _http?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        _app = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
    }

    private sealed class HeaderAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Sub", out var sub))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim("sub", sub.ToString()), new Claim("amr", "mfa")], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    /// <summary>SQLite file databases: deferred BEGIN, so an outer transaction does not hold a write lock before it writes.</summary>
    private sealed class DeferredBegin : DbTransactionInterceptor
    {
        public override InterceptionResult<DbTransaction> TransactionStarting(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
            => InterceptionResult<DbTransaction>.SuppressWithResult(((SqliteConnection)connection).BeginTransaction(IsolationLevel.Serializable, deferred: true));

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
            => new(TransactionStarting(connection, eventData, result));
    }
}
