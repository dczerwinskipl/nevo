using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.Audit.Tests;

public sealed class ManageConfiguration : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("configuration.manage", "Manage configuration");
}

/// <summary>The body a probe command runs, with the handler's DI scope.</summary>
public delegate Task<Either<Exception, Unit>> Body(IServiceProvider services, CancellationToken token);

public abstract record Probe(Body Work) : Command;

public sealed record PlainProbe(Body Work) : Probe(Work);

public sealed record AuditedProbe(Body Work) : Probe(Work);

public sealed record RetryProbe(Body Work) : Probe(Work);

public sealed record NoLogProbe(Body Work) : Probe(Work);

[RequirePermission<ManageConfiguration>]
public sealed record DeniedProbe(Body Work) : Probe(Work);

public sealed record SetSetting(string Name, string Value) : Command;

public sealed record ReadOnlyQuery(string Name) : Query<string>;

public abstract class ProbeHandlerBase<T>(IServiceProvider services) : ICommandHandler<T> where T : Probe
{
    public Task<Either<Exception, Unit>> HandleAsync(T command, IMessageContext context, CancellationToken cancellationToken)
    {
        Probes.Entered.Enqueue(typeof(T).Name);
        return command.Work(services, cancellationToken);
    }
}

public sealed class PlainProbeHandler(IServiceProvider services) : ProbeHandlerBase<PlainProbe>(services);

[Audited("probe.audited")]
public sealed class AuditedProbeHandler(IServiceProvider services) : ProbeHandlerBase<AuditedProbe>(services);

[Audited("probe.retry")]
[Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Enabled)]
public sealed class RetryProbeHandler(IServiceProvider services) : ProbeHandlerBase<RetryProbe>(services);

[Audited("probe.nolog")]
[Transactional(TransactionPropagation.Required, StoreKey = "nolog")]
public sealed class NoLogProbeHandler(IServiceProvider services) : ProbeHandlerBase<NoLogProbe>(services);

public sealed class DeniedProbeHandler(IServiceProvider services) : ProbeHandlerBase<DeniedProbe>(services);

/// <summary>Audited only by AuditAllCommands; the automatic change event is its only record.</summary>
public sealed class SetSettingHandler(ConfigDbContext db) : ICommandHandler<SetSetting>
{
    public Task<Either<Exception, Unit>> HandleAsync(SetSetting command, IMessageContext context, CancellationToken cancellationToken)
    {
        Probes.Entered.Enqueue(nameof(SetSetting));
        db.Settings.Add(new Setting { Name = command.Name, Value = command.Value });
        return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }
}

/// <summary>A query handler without [Transactional]: resolves to Supports.</summary>
[Audited("query.read")]
public sealed class ReadOnlyQueryHandler : IQueryHandler<ReadOnlyQuery, string>
{
    public Task<Either<Exception, string>> HandleAsync(ReadOnlyQuery query, IMessageContext messageContext, CancellationToken cancellationToken)
        => Task.FromResult<Either<Exception, string>>(query.Name);
}

public static class Probes
{
    public static ConcurrentQueue<string> Entered { get; } = new();

    public static readonly Type[] Handlers =
        [typeof(PlainProbeHandler), typeof(AuditedProbeHandler), typeof(RetryProbeHandler), typeof(NoLogProbeHandler), typeof(DeniedProbeHandler), typeof(SetSettingHandler)];

    public static Task<Either<Exception, Unit>> Ok() => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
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

public static class MessagingHostExtensions
{
    /// <summary>Messaging, CQRS and transactional messaging on top of <see cref="ConfigHost"/>; the audit log has the message integration.</summary>
    public static ConfigHost WithMessagingAudit(
        this ConfigHost host,
        Action<EntityFrameworkAuditLogBuilder<ConfigDbContext>>? log = null,
        bool auditAllCommands = true,
        bool inbox = false,
        bool authorization = false,
        params Type[] extraHandlers)
    {
        var services = host.Services;
        services.AddMessages();
        services.AddCommands();
        services.AddQueries();
        services.AddTransactionalMessaging(o =>
        {
            o.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
            o.Retry.MaxDelay = TimeSpan.FromMilliseconds(5);
            o.Retry.UseJitter = false;
            o.Retry.MaxRetryAttempts = 2;
        });
        if (inbox)
        {
            services.AddSingleton<IMessageInbox, MemoryInbox>();
            services.AddInbox(o =>
            {
                o.EnableMessageLevel = false;
                o.EnableHandlerLevel = true;
            });
        }

        if (authorization)
        {
            services.AddNevoAuthorization(a => a.UseLocalRoles(_ => { }).AddPermission<ManageConfiguration>().AddMessageAuthorization());
        }

        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var type in Probes.Handlers.Concat(extraHandlers))
                o.Handlers.Add(type);
        });

        // A store without an audit log, next to the audited one.
        services.AddDbContext<OtherDbContext>(o => o.UseSqlite(host.OtherConnectionString));
        services.AddEntityFrameworkTransactions<OtherDbContext>("nolog");

        host.StartupChecks.Add(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MessageAuditStartup>>().Value.ToString());
        return host.WithAudit(
            log ?? (l => l.RequireAuditedOperation().RecordChangesOf<Setting>(c => c.IncludeValues())),
            audit => audit.AddMessageAudit(o => o.AuditAllCommands = auditAllCommands));
    }

    public static async Task<Either<Exception, Unit>> Dispatch(this ConfigHost host, Command command)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, default);
    }
}
