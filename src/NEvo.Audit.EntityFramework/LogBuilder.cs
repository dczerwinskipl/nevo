using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Audit.EntityFramework;

/// <summary>A narrowly permitted write outside an audited operation (admission row 7). Consulted last: it can lift only row 8.</summary>
public interface IAuditWriteExemption
{
    /// <summary>The whole pending set of the save; false rejects the save.</summary>
    bool AllowsSave(AuditSaveRequest request);

    /// <summary>One command execution (also query-cache hits); may consume a one-shot permit.</summary>
    bool AllowsCommand(AuditCommandRequest request);
}

public sealed record AuditSaveRequest(string StoreKey, DbContext Context, IReadOnlyList<EntityEntry> Changes);

public sealed record AuditCommandRequest(string StoreKey, DbContext? Context, DbCommand Command, CommandSource Source);

/// <summary>Capture rules of automatic change events; applied at capture, before anything is serialized.</summary>
public sealed class ChangeRecordOptions<TEntity> : IChangeRecordOptions where TEntity : class
{
    private readonly System.Collections.Generic.HashSet<string> _excluded = [];
    private readonly System.Collections.Generic.HashSet<string> _redacted = [];
    private Func<TEntity, bool>? _redactWhen;

    public bool ValuesIncluded { get; private set; }

    /// <summary>Records old and new values too (default: names of changed properties only).</summary>
    public ChangeRecordOptions<TEntity> IncludeValues()
    {
        ValuesIncluded = true;
        return this;
    }

    /// <summary>The property is never captured: neither its name nor its values.</summary>
    public ChangeRecordOptions<TEntity> Exclude<TProperty>(Expression<Func<TEntity, TProperty>> property)
    {
        _excluded.Add(NameOf(property));
        return this;
    }

    /// <summary>The property's old and new values are always <see cref="AuditRedaction.Redacted"/>.</summary>
    public ChangeRecordOptions<TEntity> Redact<TProperty>(Expression<Func<TEntity, TProperty>> property)
    {
        _redacted.Add(NameOf(property));
        return this;
    }

    /// <summary>
    /// A per-entry predicate, evaluated on the original AND the current instance; when either is true (or the original is
    /// unavailable, or the predicate throws) every captured value of the entry is redacted.
    /// </summary>
    public ChangeRecordOptions<TEntity> RedactValuesWhen(Func<TEntity, bool> predicate)
    {
        _redactWhen = predicate ?? throw new ArgumentNullException(nameof(predicate));
        return this;
    }

    public bool IsExcluded(string name) => _excluded.Contains(name);

    public bool IsRedacted(string name) => _redacted.Contains(name);

    public bool HasPredicate => _redactWhen is not null;

    public bool EvaluatePredicate(object instance) => _redactWhen!((TEntity)instance);

    private static string NameOf<TProperty>(Expression<Func<TEntity, TProperty>> property)
    {
        var body = property.Body is UnaryExpression { Operand: { } operand } ? operand : property.Body;
        return body is MemberExpression member
            ? member.Member.Name
            : throw new ArgumentException("The expression must select a property of the entity.", nameof(property));
    }
}

/// <summary>Non-generic view of <see cref="ChangeRecordOptions{TEntity}"/> for the capture code.</summary>
internal interface IChangeRecordOptions
{
    bool ValuesIncluded { get; }

    bool HasPredicate { get; }

    bool IsExcluded(string name);

    bool IsRedacted(string name);

    bool EvaluatePredicate(object instance);
}

internal sealed class RecordedType(Type entityType, Func<object, bool> matches, IChangeRecordOptions options)
{
    public Type EntityType { get; } = entityType;

    public bool Matches(object entity) => matches(entity);

    /// <summary>The <see cref="ChangeRecordOptions{TEntity}"/> instance.</summary>
    public IChangeRecordOptions Options { get; } = options;
}

/// <summary>The definition of one EF audit log, shared by the store, the interceptors and the startup validation.</summary>
internal sealed class EfAuditLog(string storeKey, Type contextType)
{
    public string StoreKey { get; } = storeKey;

    public Type ContextType { get; } = contextType;

    public List<Type> TrackedContexts { get; } = [];

    public List<RecordedType> Recorded { get; } = [];

    public List<Type> Ignored { get; } = [];

    public List<Type> Exemptions { get; } = [];

    public bool RejectRawSql { get; set; }

    public bool RequireAuditedOperation { get; set; }

    public bool RequireRecords { get; set; } = true;

    private EfAuditInterceptor? _interceptor;

    /// <summary>One interceptor instance per log, shared by every tracked context (EF keys its service provider cache on it).</summary>
    public EfAuditInterceptor InterceptorFor(IServiceProvider services)
        => _interceptor ?? Interlocked.CompareExchange(ref _interceptor, new EfAuditInterceptor(this, services), null) ?? _interceptor;

    /// <summary>Registers the interceptor of each tracked context (the host's <c>AddDbContext</c> call stays unchanged).</summary>
    public List<Action<IServiceCollection>> Installers { get; } = [];

    public IEnumerable<Type> AllContexts => TrackedContexts.Prepend(ContextType).Distinct();

    public bool IsRecorded(object entity) => Recorded.Any(r => r.Matches(entity));

    public bool IsIgnored(object entity) => Ignored.Any(t => t.IsInstanceOfType(entity));
}

public sealed class EntityFrameworkAuditLogBuilder<TContext> where TContext : DbContext
{
    private readonly EfAuditLog _log;

    internal EntityFrameworkAuditLogBuilder(EfAuditLog log) => _log = log;

    /// <summary>
    /// One event per added, modified or deleted <typeparamref name="TEntity"/>, written automatically in the operation's
    /// transaction. A change of such an entity outside an audited operation is rejected before SQL.
    /// </summary>
    public EntityFrameworkAuditLogBuilder<TContext> RecordChangesOf<TEntity>(Action<ChangeRecordOptions<TEntity>>? configure = null)
        where TEntity : class
    {
        var options = new ChangeRecordOptions<TEntity>();
        configure?.Invoke(options);
        _log.Recorded.RemoveAll(r => r.EntityType == typeof(TEntity));
        _log.Recorded.Add(new RecordedType(typeof(TEntity), e => e is TEntity, options));
        return this;
    }

    /// <summary><c>ExecuteSqlRaw</c>, <c>FromSql</c> and unknown command sources are always rejected.</summary>
    public EntityFrameworkAuditLogBuilder<TContext> RejectRawSql()
    {
        _log.RejectRawSql = true;
        return this;
    }

    /// <summary>Attribution and completeness only: changes of the type do not count toward completeness. It never admits a write.</summary>
    public EntityFrameworkAuditLogBuilder<TContext> IgnoreChangesOf<TEntity>() where TEntity : class
    {
        _log.Ignored.Add(typeof(TEntity));
        return this;
    }

    /// <summary>The other context shares this log's store: its saves and commands are admitted and attributed too.</summary>
    public EntityFrameworkAuditLogBuilder<TContext> TrackChangesIn<TOtherContext>() where TOtherContext : DbContext
    {
        _log.TrackedContexts.Add(typeof(TOtherContext));
        _log.Installers.Add(services => services.ConfigureDbContext<TOtherContext>(
            (sp, options) => options.AddInterceptors(_log.InterceptorFor(sp))));
        return this;
    }

    /// <summary>No change to the store outside an audited operation (admission rows 6 and 8).</summary>
    public EntityFrameworkAuditLogBuilder<TContext> RequireAuditedOperation()
    {
        _log.RequireAuditedOperation = true;
        return this;
    }

    /// <summary>A narrow maintenance path outside operations (admission row 7); resolved from DI (registered as a singleton unless the application registered it already).</summary>
    public EntityFrameworkAuditLogBuilder<TContext> AllowOutsideOperation<TExemption>() where TExemption : class, IAuditWriteExemption
    {
        _log.Exemptions.Add(typeof(TExemption));
        _log.Installers.Add(services => Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton<TExemption>(services));
        return this;
    }

    /// <summary>Completeness (default true): an operation that changed state must have written a record of its own.</summary>
    public EntityFrameworkAuditLogBuilder<TContext> RequireRecords(bool required = true)
    {
        _log.RequireRecords = required;
        return this;
    }
}
