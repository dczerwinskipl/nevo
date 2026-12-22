using System.Collections.Concurrent;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Management;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;

namespace NEvo.Iam.Tests;

public sealed class ApproveInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.approve", "Approve invoices").InGroup("Invoices").ScopedBy(TenantRead.Tenant);
}

public sealed class ExportInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.export", "Export invoices").InGroup("Invoices");
}

/// <summary>
/// A full IAM host for management and bootstrap tests: messaging with commands and queries, message authorization with the IAM
/// provider, the business permissions and the role templates <c>accountant</c> (<c>invoices.read</c>) and <c>archivist</c>
/// (<c>invoices.archive</c>). <see cref="StartAsync"/> runs the IAM hosted services in their registration order.
/// </summary>
internal sealed class ManagementHost : IAsyncDisposable
{
    private ManagementHost(IamTestHost host) => Host = host;

    public IamTestHost Host { get; }

    public CapturingLogs Logs { get; } = new();

    public static ManagementHost Create(
        string? bootstrapSubject = null,
        string? nonce = null,
        string[]? grants = null,
        string? path = null,
        bool inbox = false,
        Action<NevoAuthorizationBuilder>? permissions = null,
        Action<IServiceCollection>? services = null,
        IInterceptor? interceptor = null,
        string? sqlServer = null,
        Action<NEvo.Messaging.Transactions.TransactionalMessagingOptions>? messaging = null,
        params (string Key, string Value)[] settings)
    {
        var config = new List<(string, string)>(settings);
        if (bootstrapSubject is not null)
            config.Add(("Iam:Bootstrap:AdministratorSubject", bootstrapSubject));
        if (nonce is not null)
            config.Add(("Iam:Bootstrap:Nonce", nonce));
        for (var i = 0; i < (grants?.Length ?? 0); i++)
            config.Add(($"Iam:Bootstrap:Grants:{i}", grants![i]));

        var host = new IamTestHost(path, sqlServer).WithMessaging(messaging);
        var management = new ManagementHost(host);
        host.Services.AddSingleton<ILoggerProvider>(management.Logs);
        host.Services.AddQueries();
        host.Services.AddNevoAuthorization(a =>
        {
            a.UseNevoIam().AddPermission<TenantRead>().AddPermission<Archive>().AddPermission<ApproveInvoices>().AddMessageAuthorization();
            permissions?.Invoke(a);
        });
        if (inbox)
        {
            host.Services.AddSingleton<IMessageInbox, MemoryInbox>();
            host.Services.AddInbox(o =>
            {
                o.EnableMessageLevel = false;
                o.EnableHandlerLevel = true;
            });
        }

        if (interceptor is not null)
            host.Interceptors.Add(interceptor);
        services?.Invoke(host.Services);
        host.WithIam(
            iam => iam
                .AddRoleTemplate("accountant", "Accountant", r => r.Grants<TenantRead>())
                .AddRoleTemplate("archivist", "Archivist", r => r.Grants<Archive>()),
            configuration: IamTestHost.Configuration([.. config]));
        host.Build();
        return management;
    }

    /// <summary>Catalog sync, then bootstrap (the hosted services in registration order).</summary>
    public async Task StartAsync()
    {
        foreach (var hosted in Host.Provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>())
            await hosted.StartAsync(default);
    }

    public IamBootstrap Bootstrap => Host.Provider.GetRequiredService<IamBootstrap>();

    public async Task<Either<Exception, Unit>> As(string subject, Command command)
    {
        await using var scope = Host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(Principal.ParseKey(subject))))
            return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, default);
    }

    public async Task<Either<Exception, T>> Query<T>(string subject, Query<T> query)
    {
        await using var scope = Host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(Principal.ParseKey(subject))))
            return await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(query, default);
    }

    /// <summary>The subject's effective grants of <typeparamref name="TPermission"/>, resolved in a new frame and scope.</summary>
    public async Task<IReadOnlyList<Grant>> GrantsOf<TPermission>(string subject) where TPermission : IPermissionDefinition
    {
        await using var scope = Host.Scope();
        using (scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(Principal.ParseKey(subject))))
        {
            var access = await scope.ServiceProvider.GetRequiredService<IAuthorizer>().For<TPermission>().GetAccessAsync(default);
            var handle = access.Match(h => h, e => throw e);
            return (await handle.GetGrantsAsync(default)).Match(g => g, e => throw e);
        }
    }

    public List<T> Rows<T>() where T : class => Host.Read(db => db.Set<T>().AsNoTracking().ToList());

    public List<AuditRecord> Audits() => Host.Read(db => db.AuditRecords().ToList());

    public List<AuditRecord> Failures() => Audits().Where(a => a.Source == AuditRecordSource.FinalOutcome).ToList();

    public List<AuditRecord> Successes() => Audits().Where(a => a.Source == AuditRecordSource.Operation).ToList();

    /// <summary>The ids of the subject's stored assignments of a role.</summary>
    public List<RoleAssignmentEntity> Assignments(string subject)
    {
        var principal = Principal.ParseKey(subject);
        var kind = principal.Kind.ToString().ToLowerInvariant();
        return Rows<RoleAssignmentEntity>().Where(a => a.SubjectKind == kind && a.SubjectId == principal.Id).ToList();
    }

    public List<DirectGrantEntity> DirectGrants(string subject)
    {
        var principal = Principal.ParseKey(subject);
        var kind = principal.Kind.ToString().ToLowerInvariant();
        return Rows<DirectGrantEntity>().Where(g => g.SubjectKind == kind && g.SubjectId == principal.Id).ToList();
    }

    public ValueTask DisposeAsync() => Host.DisposeAsync();

    public static ScopeDto Tenants(params string[] values) => new(new Dictionary<string, ScopeValueDto> { ["tenant"] = ScopeValueDto.Of(values) });

    public static ScopeDto AllTenants { get; } = new(new Dictionary<string, ScopeValueDto> { ["tenant"] = ScopeValueDto.All });

    public static SubjectRef User(string id) => new("user", id);

    public static IReadOnlySet<string> TenantsOf(Grant grant)
        => grant.Constraints["tenant"] is ScopeConstraint.Values values ? values.Items.ToHashSet() : new System.Collections.Generic.HashSet<string> { "*" };
}

/// <summary>An in-memory handler-level inbox: the second delivery of a message to a handler is a duplicate.</summary>
public sealed class MemoryInbox : IMessageInbox
{
    private readonly ConcurrentDictionary<(Guid, Type), byte> _processed = new();

    public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => Task.FromResult<Either<Exception, bool>>(false);

    public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => Task.FromResult<Either<Exception, bool>>(_processed.ContainsKey((message.Id, handler.HandlerDescription.HandlerType)));

    public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => Task.FromResult<Either<Exception, Unit>>(Unit.Default);

    public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        _processed[(message.Id, handler.HandlerDescription.HandlerType)] = 0;
        return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }
}

public sealed class CapturingLogs : ILoggerProvider
{
    public ConcurrentQueue<(LogLevel Level, string Category, string Message)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturingLogs owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => owner.Entries.Enqueue((logLevel, category, formatter(state, exception)));
    }
}
