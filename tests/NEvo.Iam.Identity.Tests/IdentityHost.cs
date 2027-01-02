using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using LanguageExt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Booking.Identity.Api;
using NEvo.Iam.Identity.Clients;
using NEvo.Transactions;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using OpenIddict.Validation.AspNetCore;

namespace NEvo.Iam.Identity.Tests;

public sealed record TokenResponse(HttpStatusCode Status, JsonElement Body)
{
    public string AccessToken => Body.GetProperty("access_token").GetString()!;

    public string RefreshToken => Body.GetProperty("refresh_token").GetString()!;

    public string? Error => Body.ValueKind == JsonValueKind.Object && Body.TryGetProperty("error", out var error) ? error.GetString() : null;
}

/// <summary>
/// A full identity host over a relational database (a SQLite <b>file</b> unless a SQL Server connection string is given): messaging
/// with transactional messaging, NEvo.Iam, NEvo.Iam.Identity, the real OpenIddict server and an ASP.NET Core test server.
/// </summary>
public sealed class IdentityHost : IAsyncDisposable
{
    public const string RedirectUri = "https://client.test/callback";

    /// <summary>The host's <c>Iam:Identity:TrustedRedirectUris</c> unless a test gives its own.</summary>
    public static readonly string[] DefaultTrusted =
    [
        RedirectUri, "https://client.test/next", "https://client.test/other", "https://client.test/r", "https://a.test/", "com.example.app:/callback"
    ];

    public const string WebClient = "web";
    public const string ServiceClient = "worker";
    public const string Secret = "worker-secret-1";
    public const string Password = "Pa55word!-Long";

    internal static readonly X509Certificate2 Signing = Certificate("signing", X509KeyUsageFlags.DigitalSignature);
    internal static readonly X509Certificate2 Encryption = Certificate("encryption", X509KeyUsageFlags.KeyEncipherment);

    private readonly string? _file;
    private IInterceptor? _interceptor;

    private IdentityHost(string? file, string connectionString, bool sqlServer)
    {
        _file = file;
        ConnectionString = connectionString;
        SqlServer = sqlServer;
    }

    public string ConnectionString { get; }

    /// <summary>The SQLite file; a later host given it as <c>database</c> continues on the same data.</summary>
    public string? DatabaseFile => _file;

    /// <summary>Leaves the SQLite file behind for a later host.</summary>
    public bool KeepDatabase { get; set; }

    public bool SqlServer { get; }

    public WebApplication App { get; private set; } = default!;

    public CommandSpy Spy { get; } = new();

    public HttpClient Client { get; private set; } = default!;

    public IServiceProvider Services => App.Services;

    public static async Task<IdentityHost> StartAsync(
        string? sqlServer = null,
        Action<IServiceCollection>? services = null,
        Action<IServiceCollection>? servicesBeforeIdentity = null,
        Action<IamIdentityBuilder>? identity = null,
        string environment = "Testing",
        bool certificates = true,
        bool start = true,
        bool seed = true,
        Action<WebApplication>? pipeline = null,
        string? database = null,
        bool identityModule = true,
        bool? identityPermissions = null,
        IInterceptor? interceptor = null,
        IReadOnlyList<string>? trusted = null,
        string prefix = "/iam",
        params (string Key, string Value)[] settings)
    {
        var file = sqlServer is null ? database ?? Path.Combine(Path.GetTempPath(), $"nevo-identity-{Guid.NewGuid():N}.db") : null;
        var host = new IdentityHost(file, sqlServer ?? $"Data Source={file};Default Timeout=10;Pooling=False", sqlServer is not null)
        {
            _interceptor = interceptor
        };

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WithoutSettingsFiles();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var values = new Dictionary<string, string?>
        {
            ["Iam:ApplicationSource"] = "tests",
            // Every test request has the same (absent) remote address.
            ["Iam:Identity:AccountRequestLimit"] = "1000"
        };
        trusted ??= DefaultTrusted;
        for (var i = 0; i < trusted.Count; i++)
            values[$"Iam:Identity:TrustedRedirectUris:{i}"] = trusted[i];
        foreach (var (key, value) in settings)
            values[key] = value;
        builder.Configuration.AddInMemoryCollection(values);

        var collection = builder.Services;
        collection.AddMessages();
        collection.AddCommands();
        collection.AddQueries();
        collection.AddTransactionalMessaging();
        collection.AddEntityFrameworkMessageTransactions();
        collection.AddNevoIam(builder.Configuration, iam => iam.UseDbContext(host.ConfigureContext));
        collection.AddNevoAuthorization(a =>
        {
            a.UseNevoIam().AddMessageAuthorization().AddHttpIdentity();
            if (identityPermissions ?? identityModule)
                a.AddPermissionsFrom(typeof(IamUser).Assembly);
        });
        // The management API takes bearer tokens.
        collection.AddAuthorization(options => options.DefaultPolicy =
            new AuthorizationPolicyBuilder(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme).RequireAuthenticatedUser().Build());
        servicesBeforeIdentity?.Invoke(collection);
        if (identityModule)
            collection.AddNevoIamIdentity(builder.Configuration, options =>
        {
            if (certificates)
                options.UseSigningCertificate(Signing).UseEncryptionCertificate(Encryption);
            options.AddScope("api", "orders-api");
            identity?.Invoke(options);
        });
        if (identityModule)
        {
            collection.AddOpenIddict().AddValidation(validation =>
            {
                validation.UseLocalServer();
                validation.UseAspNetCore();
            });
        }
        services?.Invoke(collection);

        var app = host.App = builder.Build();
        pipeline?.Invoke(app);
        if (identityModule)
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapNevoIamIdentity(prefix);
            app.MapNevoIamLogin();
            MapTestEndpoints(app);
        }

        if (!start)
            return host;

        // The schema must exist before the IAM hosted services start.
        await using (var scope = app.Services.CreateAsyncScope())
        await using (var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync())
            await db.Database.EnsureCreatedAsync();
        await app.StartAsync();

        host.Client = app.GetTestServer().CreateClient();
        host.Client.BaseAddress = new Uri("https://localhost");

        if (seed && identityModule)
        {
            await host.RegisterAsync(new ClientRegistration(WebClient, "Web application")
            {
                RedirectUris = [new Uri(RedirectUri)],
                GrantTypes = ["authorization_code", "refresh_token"],
                Scopes = ["api"]
            });
            await host.RegisterAsync(new ClientRegistration(ServiceClient, "Worker")
            {
                Secret = Secret,
                GrantTypes = ["client_credentials"],
                Scopes = ["api"]
            });
        }

        host.Spy.Clear();
        return host;
    }

    private void ConfigureContext(DbContextOptionsBuilder options)
    {
        if (SqlServer)
            options.UseSqlServer(ConnectionString);
        else
            options.UseSqlite(ConnectionString).AddInterceptors(new DeferredBegin());

        if (_interceptor is not null)
            options.AddInterceptors(_interceptor);
        options.AddInterceptors(Spy)
            // The audit interceptor is a singleton interceptor per host (part of EF's internal service-provider key); a test run builds many hosts.
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
    }

    private static void MapTestEndpoints(WebApplication app)
    {
        app.MapPost("/test/sign-in", async (string user, SignInManager<IamUser> signIn) =>
        {
            await signIn.SignInAsync((await signIn.UserManager.FindByNameAsync(user))!, isPersistent: false);
            return Results.Ok();
        });
        app.MapPost("/test/two-factor", async (string user, HttpContext context, UserManager<IamUser> users) =>
        {
            var id = (await users.FindByNameAsync(user))!.Id;
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, id)], IdentityConstants.TwoFactorUserIdScheme));
            await context.SignInAsync(IdentityConstants.TwoFactorUserIdScheme, principal);
            return Results.Ok();
        });
        app.MapGet("/test/whoami", (HttpContext context) =>
            {
                var identity = context.RequestServices.GetServices<NEvo.Authorization.Extensibility.IExecutionIdentitySource>()
                    .OrderBy(s => s.Priority)
                    .Select(s => s.TryGetIdentity())
                    .First(i => i.IsSome)
                    .Match(i => i, () => throw new InvalidOperationException());
                return Results.Text($"{identity.Actor.Kind}:{identity.Actor.Id}");
            })
            .RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute
            {
                AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme
            });
    }

    public AsyncServiceScope Scope() => Services.CreateAsyncScope();

    /// <summary>One audited IAM operation; <paramref name="record"/> false leaves it without a success record.</summary>
    public async Task<Either<Exception, Unit>> Operation(Func<IServiceProvider, Task> work, bool record = true, string name = "test.operation")
    {
        await using var scope = Scope();
        return await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            name,
            new TransactionPolicy(StoreKey: IamPersistence.StoreKey),
            async (inner, _) =>
            {
                await work(inner);
                if (record)
                    inner.GetRequiredService<IAuditLog>().Record(new AuditEvent(name));
                return Unit.Default;
            });
    }

    internal async Task RegisterAsync(ClientRegistration client)
    {
        await using var scope = Scope();
        Ok(await scope.ServiceProvider.GetRequiredService<IamClientRegistrations>().RegisterAsync(client, default));
    }

    public async Task<IamUser> CreateUserAsync(string name)
    {
        var user = new IamUser(name) { Email = $"{name}@client.test" };
        Ok(await Operation(async services =>
        {
            var result = await services.GetRequiredService<UserManager<IamUser>>().CreateAsync(user, Password);
            result.Succeeded.Should().BeTrue(string.Join(",", result.Errors.Select(e => e.Code)));
        }));
        return user;
    }

    public Task ChangeUserAsync(string id, Func<UserManager<IamUser>, IamUser, Task<IdentityResult>> change)
        => Ok(Operation(async services =>
        {
            var users = services.GetRequiredService<UserManager<IamUser>>();
            (await change(users, (await users.FindByIdAsync(id))!)).Succeeded.Should().BeTrue();
        }));

    public static void Ok(Either<Exception, Unit> result) => result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));

    private static async Task Ok(Task<Either<Exception, Unit>> result) => Ok(await result);

    public static Exception Error(Either<Exception, Unit> result)
        => result.Match(_ => throw new Xunit.Sdk.XunitException("The operation succeeded."), e => e);

    /// <summary>A fresh DI scope with a new, read-only IamDbContext.</summary>
    public T Read<T>(Func<IamDbContext, T> read)
    {
        using var scope = Services.CreateScope();
        using var db = scope.ServiceProvider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        return read(db);
    }

    public List<AuditRecord> Audits() => Read(db => db.AuditRecords().ToList());

    public List<OpenIddictEntityFrameworkCoreToken> Tokens() => Read(db => db.Set<OpenIddictEntityFrameworkCoreToken>().AsNoTracking().ToList());

    public List<OpenIddictEntityFrameworkCoreAuthorization> Authorizations()
        => Read(db => db.Set<OpenIddictEntityFrameworkCoreAuthorization>().AsNoTracking().ToList());

    public IamUser? User(string id) => Read(db => db.Set<IamUser>().AsNoTracking().SingleOrDefault(u => u.Id == id));

    // ---- protocol ------------------------------------------------------------------------------------------------------------

    public async Task<TokenResponse> TokenAsync(params (string Key, string Value)[] form)
    {
        var response = await Client.PostAsync("/connect/token", Form(form));
        var text = await response.Content.ReadAsStringAsync();
        return new TokenResponse(response.StatusCode, text.Length > 0 ? JsonDocument.Parse(text).RootElement.Clone() : default);
    }

    public Task<TokenResponse> ClientCredentialsAsync()
        => TokenAsync(("grant_type", "client_credentials"), ("client_id", ServiceClient), ("client_secret", Secret), ("scope", "api"));

    public Task<TokenResponse> RefreshAsync(string refreshToken)
        => TokenAsync(("grant_type", "refresh_token"), ("client_id", WebClient), ("refresh_token", refreshToken));

    public static FormUrlEncodedContent Form(params (string Key, string Value)[] values)
        => new(values.Select(v => new KeyValuePair<string, string>(v.Key, v.Value)));

    public async Task<string> CookieAsync(string path)
    {
        var response = await Client.PostAsync(path, null);
        response.EnsureSuccessStatusCode();
        return string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
    }

    public async Task<HttpResponseMessage> GetAsync(string path, string? cookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        return await Client.SendAsync(request);
    }

    public static string AuthorizePath(string challenge, string scope = "api offline_access", bool pkce = true, string? extra = null)
        => $"/connect/authorize?response_type=code&client_id={WebClient}&redirect_uri={Uri.EscapeDataString(RedirectUri)}"
           + $"&scope={Uri.EscapeDataString(scope)}&state=s1"
           + (pkce ? $"&code_challenge={challenge}&code_challenge_method=S256" : "")
           + extra;

    public static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string Query(Uri uri, string name)
        => Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query).TryGetValue(name, out var value) ? value.ToString() : "";

    /// <summary>Signs the user in and runs the authorization code flow with PKCE.</summary>
    public async Task<TokenResponse> AuthorizationCodeAsync(string user)
    {
        var cookie = await CookieAsync($"/test/sign-in?user={user}");
        var (verifier, challenge) = Pkce();
        var response = await GetAsync(AuthorizePath(challenge), cookie);
        response.StatusCode.Should().Be(HttpStatusCode.Found, await response.Content.ReadAsStringAsync());
        var code = Query(response.Headers.Location!, "code");
        code.Should().NotBeEmpty(response.Headers.Location!.ToString());
        var tokens = await ExchangeAsync(code, verifier);
        tokens.Status.Should().Be(HttpStatusCode.OK, tokens.Body.ToString());
        return tokens;
    }

    public Task<TokenResponse> ExchangeAsync(string code, string verifier)
        => TokenAsync(("grant_type", "authorization_code"), ("client_id", WebClient), ("code", code),
            ("code_verifier", verifier), ("redirect_uri", RedirectUri));

    public static JsonElement Claims(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        return JsonDocument.Parse(Convert.FromBase64String(payload)).RootElement.Clone();
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static X509Certificate2 Certificate(string name, X509KeyUsageFlags usage, int years = 1)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=nevo-test-{name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, critical: true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(years));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12, "p"), "p", X509KeyStorageFlags.Exportable);
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        await App.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (_file is not null && !KeepDatabase)
            try { File.Delete(_file); } catch (IOException) { }
    }
}

/// <summary>SQLite file databases: deferred BEGIN, so a transaction does not hold a write lock before it writes.</summary>
public sealed class DeferredBegin : DbTransactionInterceptor
{
    public override InterceptionResult<DbTransaction> TransactionStarting(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
        => InterceptionResult<DbTransaction>.SuppressWithResult(((SqliteConnection)connection).BeginTransaction(IsolationLevel.Serializable, deferred: true));

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        => new(TransactionStarting(connection, eventData, result));
}

/// <summary>
/// Records every command that <b>was executed</b> (a command rejected before SQL never appears) with its EF command source and every
/// COMMIT, and injects audit-insert faults.
/// </summary>
public sealed class CommandSpy : DbCommandInterceptor, IDbTransactionInterceptor
{
    private readonly ConcurrentQueue<(string Text, CommandSource Source)> _events = new();
    private int _auditFaults;
    private int _commitFault;

    /// <summary>The next COMMIT throws: after the database committed when <paramref name="committed"/>, otherwise instead of it.</summary>
    public void FailCommit(bool committed) => Volatile.Write(ref _commitFault, committed ? 2 : 1);

    public ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        var fault = Interlocked.Exchange(ref _commitFault, 0);
        if (fault == 2)
            transaction.Commit();
        if (fault != 0)
            throw new InvalidOperationException("Injected commit fault.");
        return new(result);
    }

    public int Commits => _events.Count(e => e.Text == "COMMIT");

    /// <summary>The executed data-changing statements that touch <paramref name="table"/>.</summary>
    public IReadOnlyList<string> Writes(string table)
        => _events.Select(e => e.Text).Where(t => (t.Contains("UPDATE ", StringComparison.Ordinal) || t.Contains("DELETE ", StringComparison.Ordinal)
                                                   || t.Contains("INSERT ", StringComparison.Ordinal))
                                                  && t.Contains(table, StringComparison.Ordinal)).ToList();

    /// <summary>The executed set-based statements (ExecuteUpdate/ExecuteDelete).</summary>
    public IReadOnlyList<string> Bulk()
        => _events.Where(e => e.Source is CommandSource.ExecuteUpdate or CommandSource.ExecuteDelete).Select(e => e.Text).ToList();

    public void Clear() => _events.Clear();

    public void FailAuditInserts() => Volatile.Write(ref _auditFaults, 1);

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Fault(command);
        return new(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Fault(command);
        return new(result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        _events.Enqueue((command.CommandText, eventData.CommandSource));
        return new(result);
    }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        _events.Enqueue((command.CommandText, eventData.CommandSource));
        return new(result);
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => _events.Enqueue(("COMMIT", default));

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _events.Enqueue(("COMMIT", default));
        return Task.CompletedTask;
    }

    private void Fault(DbCommand command)
    {
        if (command.CommandText.Contains("audit_records", StringComparison.Ordinal)
            && command.CommandText.Contains("INSERT", StringComparison.Ordinal)
            && Interlocked.Exchange(ref _auditFaults, 0) == 1)
        {
            throw new InvalidOperationException("Injected audit insert fault.");
        }
    }
}

internal static class TestHostConfiguration
{
    /// <summary>
    /// The settings files of the example identity host are copied to the output of this project; a host built here must not read them.
    /// </summary>
    public static void WithoutSettingsFiles(this WebApplicationBuilder builder)
    {
        var sources = ((IConfigurationBuilder)builder.Configuration).Sources;
        foreach (var file in sources.OfType<JsonConfigurationSource>().ToList())
            sources.Remove(file);
    }
}
