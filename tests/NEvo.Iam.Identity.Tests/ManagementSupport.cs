using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LanguageExt;
using NEvo.Iam.Tests;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Identity.Clients;
using NEvo.Audit.Internal;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Iam.Identity.Tests;

public sealed class CapturedLogs : ILoggerProvider
{
    public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

    public string Text => string.Join("\n", Entries.Select(e => e.Message));

    public ILogger CreateLogger(string categoryName) => new Logger(this);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturedLogs owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => owner.Entries.Enqueue((logLevel, formatter(state, exception) + " " + exception));
    }
}

/// <summary>
/// An identity host with a bootstrapped administrator account (<see cref="Root"/>), a password reset sender and captured logs.
/// Commands and queries are dispatched in-process as a subject, or over HTTP with a client's token.
/// </summary>
internal sealed class ManagementIdentityHost : IAsyncDisposable
{
    public const string Root = "user:root";

    private ManagementIdentityHost()
    {
    }

    public IdentityHost Host { get; private set; } = default!;

    public SentResets Resets { get; } = new();

    public CapturedLogs Logs { get; } = new();

    public static async Task<ManagementIdentityHost> StartAsync(
        string environment = "Testing", string? sqlServer = null, IInterceptor? interceptor = null, string? database = null,
        bool sender = true, bool createRoot = true, Action<IServiceCollection>? services = null,
        IReadOnlyList<string>? trusted = null, bool seed = true,
        params (string Key, string Value)[] settings)
    {
        var management = new ManagementIdentityHost();
        management.Host = await IdentityHost.StartAsync(
            sqlServer,
            collection =>
            {
                collection.AddSingleton<ILoggerProvider>(management.Logs);
                collection.AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name);
                if (sender)
                    collection.AddSingleton<IEmailSender<IamUser>>(management.Resets);
                services?.Invoke(collection);
            },
            environment: environment,
            interceptor: interceptor,
            database: database,
            seed: seed && database is null,
            trusted: trusted,
            settings: [("Iam:Bootstrap:AdministratorSubject", Root), .. settings]);
        if (createRoot)
            await management.AccountAsync("root");
        management.Host.Spy.Clear();
        return management;
    }

    /// <summary>An account whose id is <paramref name="id"/>, with the test password.</summary>
    public async Task<IamUser> AccountAsync(string id)
    {
        var user = new IamUser(id) { Id = id, Email = $"{id}@client.test" };
        IdentityHost.Ok(await Host.Operation(async services =>
            (await services.GetRequiredService<UserManager<IamUser>>().CreateAsync(user, IdentityHost.Password)).Succeeded.Should().BeTrue()));
        return user;
    }

    public async Task<Either<Exception, Unit>> As(string subject, Command command)
    {
        await using var scope = Host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(MfaIdentity.For(subject)))
            return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, default);
    }

    public async Task<Either<Exception, T>> Query<T>(string subject, Query<T> query)
    {
        await using var scope = Host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(MfaIdentity.For(subject)))
            return await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(query, default);
    }

    public async Task Ok(Command command, string subject = Root) => IdentityHost.Ok(await As(subject, command));

    public async Task Grant(string subject, params string[] permissions)
    {
        var parts = subject.Split(':', 2);
        foreach (var permission in permissions)
            await Ok(new GrantPermission(new SubjectRef(parts[0], parts[1]), permission, ScopeDto.None));
    }

    /// <summary>A confidential client with the given IAM permissions, and an access token of it.</summary>
    public async Task<string> ServiceTokenAsync(string clientId, params string[] permissions)
    {
        var secret = clientId + "-secret-of-thirty-two-characters";
        await Host.RegisterAsync(new ClientRegistration(clientId, clientId) { Secret = secret, GrantTypes = ["client_credentials"], Scopes = ["api"] });
        await Grant("service:" + clientId, permissions);
        var token = await Host.TokenAsync(("grant_type", "client_credentials"), ("client_id", clientId), ("client_secret", secret), ("scope", "api"));
        return token.AccessToken;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await Host.Client.SendAsync(request);
    }

    public List<AuditRecord> Records(string action) => Host.Audits().Where(a => a.Action == action).ToList();

    public List<AuditRecord> Failures() => Host.Audits().Where(a => a.Outcome != AuditOutcome.Succeeded).ToList();

    public async Task<HealthStatus> AuditHealthAsync()
        => (await Host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync()).Entries["nevo-audit"].Status;

    public ValueTask DisposeAsync() => Host.DisposeAsync();
}

/// <summary>Holds the first two saves of a changed role until both arrived, so that both operations have read the old state.</summary>
internal sealed class RoleSaveBarrier : SaveChangesInterceptor
{
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrived;
    private volatile bool _armed;

    public void Arm() => _armed = true;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (_armed && eventData.Context!.ChangeTracker.Entries().Any(e => e.Metadata.ClrType.Name == "RoleEntity" && e.State == EntityState.Modified))
        {
            if (Interlocked.Increment(ref _arrived) == 2)
                _both.SetResult();
            await _both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }

        return result;
    }
}
