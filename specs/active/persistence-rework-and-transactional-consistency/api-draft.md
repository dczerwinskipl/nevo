# Public API draft

This document defines the concrete consumer-facing .NET 9 public API, DI registration extensions, error/cancellation contracts, and realistic usage examples for **Model C** (`decisions.md`, `architecture.md`).

All conventions follow `docs/development/coding-conventions.md`: `Either<Exception, T>` for fallible operations, `Check.Null` constructor guards, async-first with `CancellationToken`, `TryAdd*` defaults in `Microsoft.Extensions.DependencyInjection`, and nullable safety.

---

## Package placement & dependencies

| Package | New / updated public surface | Dependencies |
|---|---|---|
| `NEvo.Core` | Optional `Order` on `MiddlewareConfig<TInput, TResult>` | Unchanged (zero NEvo deps) |
| `NEvo.Messaging` | Minimal local tx SPI (`NEvo.Messaging.Transactions`), `[Transactional]`, `[EventExecution]`, `EventProcessingOptions`, `InboxOptions`, pipeline stages, async `IMessageInbox` & `IMessageOutbox`, `IMessageContextAccessor.BeginScope`, `IMessageContext.CreateChildContext`, `MessageContextExtensions.GetTransactionContext` | Unchanged (`NEvo.Core`, zero EF deps) |
| `NEvo.Messaging.Cqrs` | Marker `IQuery`, `CqrsTransactionPolicyOptions`, `ConfigureCqrs(...)` extension on `TransactionalMessagingOptions`, `IMessageTransactionPolicyContributor` registrations in `AddCommands()` / `AddQueries()` | Unchanged (`NEvo.Messaging`, zero EF deps) |
| `NEvo.EntityFramework` | `IDbContext` (moved here), `IEfTransactionCoordinator`, `IEfTransaction`, `IEfConnectionScope`, `EfTransactionOptions`, EF tx exceptions, `AddEntityFrameworkTransactions`, `AddEntityFrameworkSharedConnection`, `AddTransactionalDbContext` | Unchanged (`NEvo.Core`, `Microsoft.EntityFrameworkCore.Relational`, zero Messaging deps) |
| `NEvo.Messaging.EntityFramework` | `EfMessagingTransactionProvider` (adapter), async `EntityFrameworkMessageInbox` & `EntityFrameworkMessageOutbox`, provider-agnostic EF configurations, `AddEntityFrameworkMessageTransactions`, `AddEntityFrameworkInbox`, `AddEntityFrameworkOutbox` | `NEvo.Messaging`, **`NEvo.EntityFramework`**; removes `Microsoft.EntityFrameworkCore.SqlServer` |

---

## Public types and interfaces

### 1. `NEvo.Core`

```csharp
namespace NEvo.Core;

// Backward-compatible optional Order (default 0). MiddlewareHandler stably sorts ascending by Order.
public class MiddlewareConfig<TInput, TResult>(
    IMiddleware<TInput, TResult> middleware,
    Func<TInput, bool>? shouldApply = null,
    int order = 0)
{
    public IMiddleware<TInput, TResult> Middleware { get; } = Check.Null(middleware);
    public Func<TInput, bool>? ShouldApply { get; } = shouldApply;
    public int Order { get; } = order;
}
```

### 2. `NEvo.Messaging`

#### Pipeline stages & context isolation

```csharp
namespace NEvo.Messaging.Handling;

public static class MessageProcessingStage
{
    public const int Context = 100;
    public const int Observability = 200;
    public const int Authorization = 300;
    public const int TransactionRetry = 400;
    public const int Transaction = 500;
    public const int Inbox = 600;
    public const int Custom = 700;
}

public static class MessageProcessingHandlerStage
{
    public const int Observability = 100;
    public const int Authorization = 200;
    public const int Transaction = 300;
    public const int Inbox = 400;
    public const int Resilience = 500;
    public const int Custom = 600;
}

public class MessageProcessingMiddlewareConfig(
    IMessageProcessingMiddleware middleware,
    Func<(IMessage Message, IMessageContext Context), bool>? shouldApply = null,
    int order = MessageProcessingStage.Custom)
    : MiddlewareConfig<(IMessage Message, IMessageContext Context), Either<Exception, object>>(middleware, shouldApply, order);

public class MessageProcessingHandlerMiddlewareConfig(
    IMessageProcessingHandlerMiddleware middleware,
    Func<(IMessageHandler MessageHandler, IMessage Message, IMessageContext Context), bool>? shouldApply = null,
    int order = MessageProcessingHandlerStage.Custom)
    : MiddlewareConfig<(IMessageHandler MessageHandler, IMessage Message, IMessageContext Context), Either<Exception, object>>(middleware, shouldApply, order);
```

```csharp
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.Context;

public interface IMessageContext
{
    MessageContextHeaders Headers { get; }
    Option<string> CorrelationId => Headers.CorrelationId;
    Option<string> CausationId => Headers.CausationId;
    IServiceProvider ServiceProvider { get; }

    T GetFeature<T>() where T : new();
    void SetFeature<T>(T feature) where T : new();

    /// <summary>
    /// Creates an isolated child context bound to a new DI scope with cloned headers
    /// and non-transactional ambient features (excluding any active parent transaction).
    /// </summary>
    IMessageContext CreateChildContext(IServiceProvider scopedServiceProvider);
}

public interface IMessageContextAccessor
{
    IMessageContext? MessageContext { get; set; }

    /// <summary>
    /// Binds <paramref name="context"/> for the current async execution flow without mutating
    /// any parent or sibling AsyncLocal holder, restoring the previous context on Dispose.
    /// </summary>
    IDisposable BeginScope(IMessageContext context);
}

public static class MessageContextExtensions
{
    /// <summary>
    /// Returns the transaction context for the current message execution scope.
    /// When no transaction is active, returns a non-null context with IsActive == false.
    /// </summary>
    public static ITransactionContext GetTransactionContext(this IMessageContext context);
}
```

> **Not public (R7.3):** `TransactionExecutionContext`, the `IMessageContext` feature that holds the active transaction, is `internal`. `GetTransactionContext()` / `ITransactionContext` is the only consumer-facing way to read or doom the active transaction.

#### Explicit event execution mode (replaces `ThreadingOptions.ForceSingleThread()`)

```csharp
namespace NEvo.Messaging.Events;

public enum EventExecutionMode
{
    Sequential = 0,
    Parallel = 1
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class EventExecutionAttribute(EventExecutionMode mode) : Attribute
{
    public EventExecutionMode Mode { get; } = mode;
}

public sealed class EventProcessingOptions
{
    public EventExecutionMode DefaultExecutionMode { get; set; } = EventExecutionMode.Sequential;
    public bool StopOnFirstFailureWhenNonTransactional { get; set; } = false;

    public EventProcessingOptions ForEvent<TEvent>(EventExecutionMode mode) where TEvent : Event;
    public EventExecutionMode ResolveMode(Event @event);
}
```

#### Minimal local transaction boundary SPI & policies (`NEvo.Messaging.Transactions`)

```csharp
using System.Data;
using System.Diagnostics.CodeAnalysis;

namespace NEvo.Messaging.Transactions;

public enum TransactionPropagation
{
    Required = 0,
    Supports = 1,
    RequiresNew = 2,
    Suppress = 3
}

public enum TransactionRetryMode
{
    Default = 0,
    Disabled = 1,
    Enabled = 2
}

public enum TransactionCompletionState
{
    Active = 0,
    Committed = 1,
    RolledBack = 2,
    CommitOutcomeUncertain = 3
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
public sealed class TransactionalAttribute : Attribute
{
    public TransactionalAttribute(TransactionPropagation propagation = TransactionPropagation.Required)
    {
        Propagation = propagation;
    }

    public TransactionPropagation Propagation { get; }

    /// <summary>
    /// Optional isolation level. <see cref="System.Data.IsolationLevel.Unspecified"/> (default)
    /// inherits the configured default or active outer transaction's isolation level.
    /// </summary>
    public IsolationLevel IsolationLevel { get; set; } = IsolationLevel.Unspecified;

    /// <summary>
    /// Returns <see langword="null"/> when <see cref="IsolationLevel"/> is <see cref="System.Data.IsolationLevel.Unspecified"/>,
    /// otherwise the explicitly requested <see cref="System.Data.IsolationLevel"/>.
    /// </summary>
    public IsolationLevel? GetEffectiveIsolationLevel() =>
        IsolationLevel == IsolationLevel.Unspecified ? null : IsolationLevel;

    public string? StoreKey { get; set; }
    public TransactionRetryMode Retry { get; set; } = TransactionRetryMode.Default;
}

public sealed record TransactionOptions(
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null,
    TransactionRetryMode RetryMode = TransactionRetryMode.Default);

/// <summary>
/// Policy produced by contributors and by the resolver. <see cref="TransactionRetryMode.Default"/> means
/// "not specified": an explicit <c>Disabled</c> or <c>Enabled</c> overrides
/// <see cref="TransactionalMessagingOptions.DefaultRetryMode"/>. The policy returned by the resolver
/// always carries <c>Enabled</c> or <c>Disabled</c>.
/// </summary>
public sealed record ResolvedTransactionPolicy(
    TransactionPropagation Propagation,
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null,
    TransactionRetryMode RetryMode = TransactionRetryMode.Default);

/// <summary>
/// Active local transaction handle exposed to nested middleware and handlers.
/// Commit, rollback, and disposal are lexically owned by <see cref="ITransactionProvider.ExecuteInTransactionAsync{TResult}"/>
/// so nested participants cannot prematurely commit, roll back, or dispose an outer transaction.
/// </summary>
public interface ITransactionBoundary
{
    Guid TransactionId { get; }
    string? StoreKey { get; }
    IsolationLevel? IsolationLevel { get; }
    bool IsRollbackOnly { get; }
    Exception? RollbackReason { get; }
    TransactionCompletionState State { get; }

    void MarkRollbackOnly(Exception? reason = null);
    Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default);
}

public interface ITransactionProvider
{
    /// <summary>
    /// Lexically owns the local transaction lifecycle: opens the transaction, runs <paramref name="action"/>,
    /// executes pre-commit checkpoint and commits on <c>Right &amp;&amp; !IsRollbackOnly</c>, or rolls back
    /// with <see cref="CancellationToken.None"/> on failure/cancellation/<c>IsRollbackOnly</c>, and disposes
    /// all transaction resources before returning.
    /// </summary>
    Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        TransactionOptions options,
        Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default);

    bool IsTransientFailure(Exception exception, TransactionCompletionState completionState);
}

public interface ITransactionContext
{
    ITransactionBoundary? CurrentTransaction { get; }
    bool IsActive => CurrentTransaction is not null;
    bool IsRollbackOnly => CurrentTransaction?.IsRollbackOnly ?? false;
    void MarkRollbackOnly(Exception? reason = null);
}

public interface IMessageTransactionPolicyContributor
{
    bool TryGetDefaultPolicy(IMessage message, EventExecutionMode? eventExecutionMode, out ResolvedTransactionPolicy policy);
}

public sealed class TransactionRetryOptions
{
    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromMilliseconds(100);
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(2);
    public bool UseJitter { get; set; } = true;
    public bool RetryOnConcurrencyConflict { get; set; } = false;
    public Func<Exception, TransactionCompletionState, bool>? ShouldRetry { get; set; }
}

public sealed class TransactionalMessagingOptions
{
    public TransactionPropagation DefaultMessagePropagation { get; set; } = TransactionPropagation.Supports;
    public TransactionPropagation DefaultSequentialEventPropagation { get; set; } = TransactionPropagation.Required;
    public TransactionPropagation DefaultParallelEventHandlerPropagation { get; set; } = TransactionPropagation.Suppress;
    public IsolationLevel? DefaultIsolationLevel { get; set; } = null;
    public string? DefaultStoreKey { get; set; } = null;
    public TransactionRetryMode DefaultRetryMode { get; set; } = TransactionRetryMode.Disabled;
    public TransactionRetryOptions Retry { get; } = new();

    public TransactionalMessagingOptions ForMessage<TMessage>(
        TransactionPropagation propagation,
        IsolationLevel? isolationLevel = null,
        string? storeKey = null,
        TransactionRetryMode retryMode = TransactionRetryMode.Default)
        where TMessage : IMessage;

    public TransactionalMessagingOptions ForHandler<THandler>(
        TransactionPropagation propagation,
        IsolationLevel? isolationLevel = null,
        string? storeKey = null,
        TransactionRetryMode retryMode = TransactionRetryMode.Default);

    /// <summary>
    /// Gets or creates a typed extension-options instance stored on this options object,
    /// allowing extension packages (such as NEvo.Messaging.Cqrs) to attach and read policy
    /// configuration without adding upward dependencies to NEvo.Messaging.
    /// </summary>
    public TOptions GetOrAddExtension<TOptions>() where TOptions : class, new();

    /// <summary>
    /// Attempts to retrieve a previously attached typed extension-options instance.
    /// </summary>
    public bool TryGetExtension<TOptions>([NotNullWhen(true)] out TOptions? extension)
        where TOptions : class;
}
```

#### Async-first `IMessageInbox` & `IMessageOutbox` (`NEvo.Messaging`)

```csharp
namespace NEvo.Messaging;

public interface IMessageInbox
{
    Task<Either<Exception, bool>> IsAlreadyProcessedAsync(
        IMessage message,
        IMessageContext context,
        CancellationToken cancellationToken = default);

    Task<Either<Exception, bool>> IsAlreadyProcessedAsync(
        IMessageHandler handler,
        IMessage message,
        IMessageContext context,
        CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> RegisterProcessedAsync(
        IMessage message,
        IMessageContext context,
        CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> RegisterProcessedAsync(
        IMessageHandler handler,
        IMessage message,
        IMessageContext context,
        CancellationToken cancellationToken = default);
}

public interface IMessageOutbox
{
    Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>> GetMessagesToPublishAsync(
        int count,
        int? partition = null,
        CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> SaveMessageAsync(
        MessageEnvelopeDto message,
        CancellationToken cancellationToken = default);
}

public enum ParallelEventInboxMode
{
    HandlerLevelOnly = 0,
    Disabled = 1
}

public sealed class InboxOptions
{
    /// <summary>Enables message-level idempotency for single-handler commands and sequential events.</summary>
    public bool EnableMessageLevel { get; set; } = true;

    /// <summary>
    /// Enables handler-level idempotency for non-parallel messages (default <see langword="false"/> to avoid
    /// duplicate inbox writes on single-handler commands; set <see langword="true"/> when sequential events
    /// contain <see cref="TransactionPropagation.RequiresNew"/> handlers). Parallel events are governed
    /// independently by <see cref="ParallelEventMode"/>.
    /// </summary>
    public bool EnableHandlerLevel { get; set; } = false;

    /// <summary>
    /// Enforces pipeline ordering so InboxMessageProcessingMiddleware runs strictly inside
    /// TransactionMessageProcessingMiddleware when transactional messaging is registered.
    /// Does not block explicit <see cref="TransactionPropagation.Suppress"/> or standalone
    /// <see cref="TransactionPropagation.Supports"/> operations from executing non-transactionally.
    /// </summary>
    public bool RequireTransaction { get; set; } = true;

    /// <summary>
    /// Controls inbox behavior for parallel events. <see cref="ParallelEventInboxMode.HandlerLevelOnly"/>
    /// (default) skips message-level inbox and automatically runs handler-level inbox inside each
    /// parallel handler's isolated scope regardless of <see cref="EnableHandlerLevel"/>.
    /// </summary>
    public ParallelEventInboxMode ParallelEventMode { get; set; } = ParallelEventInboxMode.HandlerLevelOnly;
}
```

#### Typed Messaging Exceptions (`NEvo.Messaging.Transactions`)

```csharp
namespace NEvo.Messaging.Transactions;

public class TransactionGuaranteeException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public class TransactionConfigurationException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public class TransactionAbortedException(Guid transactionId, string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
}

public class TransactionCommitOutcomeUncertainException(
    Guid transactionId,
    string message,
    Exception innerException,
    Exception? cleanupException = null)
    : Exception(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
    public Exception? CleanupException { get; } = cleanupException;
}

/// <summary>
/// Wraps the failure of a sequential event handler that ran in an isolated boundary
/// (<see cref="TransactionPropagation.RequiresNew"/> or <see cref="TransactionPropagation.Suppress"/>).
/// It appears inside the event's <see cref="AggregateException"/>. When every failure of an event is an
/// <see cref="IsolatedHandlerException"/>, a joined outer transaction is NOT marked rollback-only,
/// so the publisher decides. The original failure is <see cref="Exception.InnerException"/>.
/// Cancellation (<see cref="OperationCanceledException"/>) is never wrapped.
/// </summary>
public sealed class IsolatedHandlerException(
    Type handlerType,
    TransactionPropagation propagation,
    Exception innerException)
    : Exception($"Isolated event handler '{handlerType.Name}' ({propagation}) failed.", innerException)
{
    public Type HandlerType { get; } = handlerType;
    public TransactionPropagation Propagation { get; } = propagation;
}

public class DuplicateMessageProcessingException(
    Guid messageId,
    string? handlerKey,
    string message,
    Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public Guid MessageId { get; } = messageId;
    public string? HandlerKey { get; } = handlerKey;
}
```

### 3. `NEvo.Messaging.Cqrs`

```csharp
namespace NEvo.Messaging.Cqrs.Queries;

/// <summary>Non-generic marker implemented by Query&lt;TResult&gt; for O(1) policy/inbox checks.</summary>
public interface IQuery : IMessage;

public abstract record Query<TResult> : Message<TResult>, IQuery
{
    public Query() : base() { }
    public Query(Guid id, DateTime createdAt) : base(id, createdAt) { }
}
```

```csharp
namespace NEvo.Messaging.Cqrs;

public sealed class CqrsTransactionPolicyOptions
{
    public TransactionPropagation DefaultCommandPropagation { get; set; } = TransactionPropagation.Required;
    public TransactionPropagation DefaultQueryPropagation { get; set; } = TransactionPropagation.Supports;
}

public static class TransactionalMessagingOptionsCqrsExtensions
{
    /// <summary>
    /// Configures CQRS default transaction policies by mutating the
    /// <see cref="CqrsTransactionPolicyOptions"/> attached via
    /// <see cref="TransactionalMessagingOptions.GetOrAddExtension{TOptions}"/>.
    /// </summary>
    public static TransactionalMessagingOptions ConfigureCqrs(
        this TransactionalMessagingOptions options,
        Action<CqrsTransactionPolicyOptions> configure);
}
```

### 4. `NEvo.EntityFramework` (zero messaging dependency)

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace NEvo.EntityFramework;

/// <summary>
/// Minimal DbContext contract moved from NEvo.Messaging.EntityFramework to NEvo.EntityFramework.
/// Every EF Core DbContext subclass satisfies this interface without boilerplate.
/// </summary>
public interface IDbContext
{
    DatabaseFacade Database { get; }
    ChangeTracker ChangeTracker { get; }
    DbSet<TEntity> Set<TEntity>() where TEntity : class;

    int SaveChanges();
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    EntityEntry<TEntity> Add<TEntity>(TEntity entity) where TEntity : class;
    ValueTask<EntityEntry<TEntity>> AddAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class;
    EntityEntry<TEntity> Remove<TEntity>(TEntity entity) where TEntity : class;
    EntityEntry<TEntity> Update<TEntity>(TEntity entity) where TEntity : class;
}
```

```csharp
using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace NEvo.EntityFramework.Transactions;

public enum EfTransactionCompletionState
{
    Active = 0,
    Committed = 1,
    RolledBack = 2,
    CommitOutcomeUncertain = 3
}

public sealed record EfTransactionOptions(
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null);

/// <summary>
/// Active EF Core local transaction handle exposed via <see cref="IEfTransactionCoordinator.CurrentTransaction"/>.
/// Commit, rollback, detachment, and disposal are lexically owned by
/// <see cref="IEfTransactionCoordinator.ExecuteInTransactionAsync{TResult}"/>.
/// </summary>
public interface IEfTransaction
{
    Guid TransactionId { get; }
    string? StoreKey { get; }
    IsolationLevel? IsolationLevel { get; }
    DbConnection Connection { get; }
    DbTransaction DbTransaction { get; }
    bool IsRollbackOnly { get; }
    Exception? RollbackReason { get; }
    EfTransactionCompletionState State { get; }

    void MarkRollbackOnly(Exception? reason = null);
    void Enlist(DbContext dbContext);
    Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default);
}

public interface IEfConnectionScope : IAsyncDisposable
{
    DbConnection GetConnection(string? storeKey = null);
    bool HasSharedConnection(string? storeKey = null);
    ValueTask DiscardConnectionAsync(string? storeKey = null);
}

/// <summary>
/// Reusable scoped EF Core local transaction coordinator (messaging-independent).
/// </summary>
public interface IEfTransactionCoordinator
{
    IEfTransaction? CurrentTransaction { get; }
    bool HasActiveTransaction => CurrentTransaction is not null;

    Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        EfTransactionOptions options,
        Func<IEfTransaction, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> ExecuteInTransactionAsync(
        EfTransactionOptions options,
        Func<IEfTransaction, CancellationToken, Task<Either<Exception, Unit>>> action,
        CancellationToken cancellationToken = default);

    void EnlistDbContext(DbContext dbContext, string? storeKey = null);
    void EnsureEnlisted(DbContext dbContext, string? storeKey = null);
    bool IsTransientFailure(Exception exception, EfTransactionCompletionState completionState);
}

public sealed class EfTransactionBuilder
{
    public EfTransactionBuilder AddDbContext<TDbContext>(string? storeKey = null)
        where TDbContext : DbContext;

    public EfTransactionBuilder AddSharedConnection(
        Func<IServiceProvider, DbConnection> connectionFactory,
        string? storeKey = null);
}

// EF-layer typed exceptions (mapped to NEvo.Messaging.Transactions.* by EfMessagingTransactionProvider)
public class EfTransactionGuaranteeException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public class EfTransactionConfigurationException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public class EfTransactionAbortedException(Guid transactionId, string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
}

public class EfTransactionCommitOutcomeUncertainException(
    Guid transactionId,
    string message,
    Exception innerException,
    Exception? cleanupException = null)
    : Exception(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
    public Exception? CleanupException { get; } = cleanupException;
}
```

### 5. `NEvo.Messaging.EntityFramework`

```csharp
namespace NEvo.Messaging.EntityFramework;

public interface IInboxDbContext : NEvo.EntityFramework.IDbContext
{
    DbSet<InboxProcessedMessage> InboxProcessedMessages { get; }
    DbSet<InboxProcessedHandler> InboxProcessedHandlers { get; }
}

public interface IOutboxDbContext : NEvo.EntityFramework.IDbContext
{
    DbSet<OutboxMessage> OutboxMessages { get; }
}

/// <summary>Thin adapter bridging NEvo.Messaging's ITransactionProvider to NEvo.EntityFramework's IEfTransactionCoordinator.</summary>
public sealed class EfMessagingTransactionProvider(IEfTransactionCoordinator coordinator) : ITransactionProvider;

public sealed class EntityFrameworkMessageInbox(
    IInboxDbContext dbContext,
    IEfTransactionCoordinator? transactionCoordinator = null) : IMessageInbox;

public sealed class EntityFrameworkMessageOutbox(
    IOutboxDbContext dbContext,
    IEfTransactionCoordinator? transactionCoordinator = null) : IMessageOutbox;
```

```csharp
namespace NEvo.Messaging.EntityFramework.Configurations;

// Renamed from misnamed ServiceCollectionExtensions -> ModelBuilderExtensions
public static class ModelBuilderExtensions
{
    public static ModelBuilder ApplyInboxConfiguration(this ModelBuilder modelBuilder, string schema = "nEvo");
    public static ModelBuilder ApplyOutboxConfiguration(this ModelBuilder modelBuilder, string schema = "nEvo");
}
```

---

## DI registration & configuration

All DI extensions live in `namespace Microsoft.Extensions.DependencyInjection` and use `TryAdd*` defaults so consumers can override any default implementation.

### `NEvo.Messaging`

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    // Existing, updated to assign deterministic MessageProcessingStage orders
    public static IServiceCollection AddMessages(this IServiceCollection services);

    // Overload accepting explicit stage order (default: MessageProcessingStage.Custom)
    public static IServiceCollection AddMessageProcessingMiddleware<TMiddleware>(
        this IServiceCollection services,
        int order = MessageProcessingStage.Custom)
        where TMiddleware : class, IMessageProcessingMiddleware;

    public static IServiceCollection AddMessageProcessingHandlerMiddleware<TMiddleware>(
        this IServiceCollection services,
        int order = MessageProcessingHandlerStage.Custom)
        where TMiddleware : class, IMessageProcessingHandlerMiddleware;

    // Events with explicit EventProcessingOptions (default: Sequential)
    public static IServiceCollection AddEvents(
        this IServiceCollection services,
        Action<EventProcessingOptions>? configure = null);

    // Policy-driven transactional messaging (registers stage-ordered tx middlewares & policy resolver; zero EF dep)
    public static IServiceCollection AddTransactionalMessaging(
        this IServiceCollection services,
        Action<TransactionalMessagingOptions>? configure = null);

    // Registers InboxMessageProcessingMiddleware at deterministic Inbox stage (message-level and/or handler-level)
    public static IServiceCollection AddInbox(
        this IServiceCollection services,
        Action<InboxOptions>? configure = null);

    // Registers OutboxMessagePublishStrategy as IExternalMessagePublishStrategy
    public static IServiceCollection AddOutbox(this IServiceCollection services);
}
```

### `NEvo.Messaging.Cqrs`

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    // Existing entry points — updated to also register CQRS IMessageTransactionPolicyContributor
    // instances via TryAddEnumerable (Command -> Required, IQuery -> Supports, reading optional
    // CqrsTransactionPolicyOptions attached to TransactionalMessagingOptions via ConfigureCqrs).
    // Harmless when AddTransactionalMessaging() is not called; preserves zero EF Core dependency.
    public static IServiceCollection AddCommands(this IServiceCollection services);
    public static IServiceCollection AddQueries(this IServiceCollection services);
}
```

### `NEvo.EntityFramework`

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    // Reusable EF transaction coordination (single-DbContext shorthand — works with AddDbContext or Aspire AddSqlServerDbContext)
    public static IServiceCollection AddEntityFrameworkTransactions<TDbContext>(
        this IServiceCollection services,
        string? storeKey = null)
        where TDbContext : DbContext;

    // Reusable EF transaction coordination (builder overload for custom store registrations)
    public static IServiceCollection AddEntityFrameworkTransactions(
        this IServiceCollection services,
        Action<EfTransactionBuilder>? configure = null);

    // Registers scoped shared DbConnection factory for multi-DbContext modular monoliths
    public static IServiceCollection AddEntityFrameworkSharedConnection(
        this IServiceCollection services,
        Func<IServiceProvider, DbConnection> connectionFactory,
        string? storeKey = null);

    // Registers an independent module DbContext bound to the store's shared DbConnection with automatic lazy enlistment
    public static IServiceCollection AddTransactionalDbContext<TDbContext>(
        this IServiceCollection services,
        Action<IServiceProvider, DbConnection, DbContextOptionsBuilder> configureDbContext,
        string? storeKey = null)
        where TDbContext : DbContext;

    // Existing minimal migration worker (kept minimal, forwards stoppingToken to MigrateAsync)
    public static IServiceCollection AddMigrationWorker<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext;
}
```

### `NEvo.Messaging.EntityFramework`

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    // Connects NEvo.Messaging's ITransactionProvider to NEvo.EntityFramework's IEfTransactionCoordinator (multi-DbContext / already configured EF)
    public static IServiceCollection AddEntityFrameworkMessageTransactions(
        this IServiceCollection services,
        Action<EfTransactionBuilder>? configure = null);

    // Single-DbContext shorthand: calls AddEntityFrameworkTransactions<TDbContext> + registers ITransactionProvider adapter
    public static IServiceCollection AddEntityFrameworkMessageTransactions<TDbContext>(
        this IServiceCollection services,
        string? storeKey = null)
        where TDbContext : DbContext;

    // Provider-agnostic EF Inbox (TryAddScoped defaults)
    public static IServiceCollection AddEntityFrameworkInbox<TDbContext>(
        this IServiceCollection services)
        where TDbContext : DbContext, IInboxDbContext;

    // Provider-agnostic EF Outbox (TryAddScoped defaults)
    public static IServiceCollection AddEntityFrameworkOutbox<TDbContext>(
        this IServiceCollection services)
        where TDbContext : DbContext, IOutboxDbContext;
}
```

---

## Error & cancellation contracts

1. **No runtime exceptions thrown out of `Either`-returning methods:** Every fallible operation (`IMessageProcessor`, `ICommandDispatcher`, `IQueryDispatcher`, `IEventPublisher`, `IMessageInbox`, `IMessageOutbox`, `ITransactionProvider`, `ITransactionBoundary`, `IEfTransactionCoordinator`) returns `Left(Exception)` for runtime failures and cancellation. `throw` is reserved strictly for programmer precondition guards (`Check.Null`, `Check.NullOrEmpty`).
2. **Typed failure classification:**
   - `TransactionConfigurationException` — missing `ITransactionProvider`, misordered `Inbox` outside `Transaction`, contradictory message/handler `[Transactional]` attributes (only two explicit, different values conflict; unspecified `IsolationLevel` / `StoreKey` / `Retry` take the other side's value), `[Transactional]` used without `AddTransactionalMessaging()`, or `TransactionRetryMode.Enabled` declared on an `IEventHandler<TEvent>` (retry is message-level only).
   - `TransactionGuaranteeException` — incompatible `DbConnection`/`StoreKey` enlistment, parallel event requesting shared transaction, isolation-level mismatch when joining an active transaction.
   - `TransactionAbortedException` — shared transaction marked `RollbackOnly` by a failed nested operation or persistence/inbox/outbox failure (including when the outer handler swallowed the nested `Left`).
   - `TransactionCommitOutcomeUncertainException` — error or cancellation during `CommitAsync` after `COMMIT` was submitted (never retried; original exception preserved in `InnerException`).
   - `DuplicateMessageProcessingException` — concurrent inbox PK/unique constraint conflict during `RegisterProcessedAsync` (rolls back duplicate business writes inside an active transaction).
   - `IsolatedHandlerException` — failure of a sequential event handler running as `RequiresNew` / `Suppress`, inside the event's `AggregateException`. An isolated-only failure does not doom a joined outer transaction; a mixed failure does. A root event (owning its own transaction) still rolls back on `Left`.
3. **Cancellation contract:**
   - Pre-commit cancellation (before `BeginTransactionAsync`, during handler/checkpoint/inbox/outbox, or `ct.IsCancellationRequested` immediately before `CommitAsync`): transaction rolls back with `CancellationToken.None`, enlisted change trackers are cleared, transaction is detached (`UseTransaction(null)`), and `Left(OperationCanceledException)` is returned (`ConfirmedRolledBack`).
   - Mid-commit cancellation (thrown by `CommitAsync(ct)`): treated as `CommitOutcomeUncertain` (`Left(TransactionCommitOutcomeUncertainException)` with `InnerException = oce`), connection discarded, never retried.
   - Rollback/cleanup failure after an earlier failure: returns `Left(AggregateException(originalException, cleanupException))`, preserving the original error first.

---

## Consumer usage examples

The 15 examples below demonstrate concrete registration, handler implementation, policy configuration, and observable behavior for every scenario requested in `reviews/persistence-review-feedback.md` §19.

### Example 1: Messaging without any persistence dependencies

```csharp
// Packages: NEvo.Messaging, NEvo.Messaging.Cqrs (zero EF Core references)
builder.Services
    .AddMessages()
    .AddCommands()
    .AddQueries()
    .AddEvents();

public record SendWelcomeCommand(string Email) : Command;

public class SendWelcomeHandler(IEmailSender sender) : ICommandHandler<SendWelcomeCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        SendWelcomeCommand command, IMessageContext context, CancellationToken ct)
    {
        await sender.SendAsync(command.Email, ct);
        return Unit.Default;
    }
}
// Behavior: Executes with zero transaction provider and zero EF Core dependencies.
```

### Example 2: Simple service with one `DbContext` and transactional commands

```csharp
// Standard Aspire or EF Core registration — NO settings.DisableRetry = true required!
builder.AddSqlServerDbContext<AppDbContext>("AppSql");

builder.Services
    .AddMessages()
    .AddCommands()
    .AddQueries()
    .AddEvents()
    .AddTransactionalMessaging()
    .AddEntityFrameworkMessageTransactions<AppDbContext>();

public record CreateCustomerCommand(Guid Id, string Name) : Command;

public class CreateCustomerHandler(AppDbContext db) : ICommandHandler<CreateCustomerCommand>
{
    public Task<Either<Exception, Unit>> HandleAsync(
        CreateCustomerCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        db.Customers.Add(new Customer(cmd.Id, cmd.Name));
        return UnitExt.DefaultEitherTask; // Flushed at pre-commit checkpoint, committed once
    }
}
// Behavior: Command defaults to Required. Opens a local EF transaction (suspending EF retrying
// execution strategy cleanly for a single attempt), flushes AppDbContext at pre-commit, commits once.
```

### Example 3: Standalone queries without managed transactions

```csharp
public record GetCustomerQuery(Guid CustomerId) : Query<Option<CustomerDto>>;

public class GetCustomerHandler(AppDbContext db) : IQueryHandler<GetCustomerQuery, Option<CustomerDto>>
{
    public async Task<Either<Exception, Option<CustomerDto>>> HandleAsync(
        GetCustomerQuery query, IMessageContext ctx, CancellationToken ct)
    {
        var customer = await db.Customers
            .AsNoTracking()
            .Where(c => c.Id == query.CustomerId)
            .Select(c => new CustomerDto(c.Id, c.Name))
            .FirstOrDefaultAsync(ct);

        return Prelude.Optional(customer);
    }
}
// Behavior: Query defaults to Supports. Dispatched standalone via IQueryDispatcher, NO transaction
// is created, and EF Core's built-in retrying execution strategy works normally for transient read errors.
```

### Example 4: Queries participating in an existing transaction

```csharp
public class UpdateCustomerAndReturnSummaryHandler(
    AppDbContext db,
    IQueryDispatcher queries) : ICommandHandler<UpdateCustomerCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        UpdateCustomerCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        var customer = await db.Customers.FindAsync([cmd.Id], ct);
        if (customer is null) return new KeyNotFoundException($"Customer {cmd.Id} not found.");

        customer.Rename(cmd.NewName);

        // Pre-nested-dispatch checkpoint flushes customer rename into the open DbTransaction
        // BEFORE GetCustomerQuery executes with Supports (joining the same transaction).
        var summary = await queries.DispatchAsync(new GetCustomerQuery(cmd.Id), ct);
        return summary.Map(_ => Unit.Default);
    }
}
// Behavior: GetCustomerQuery joins the active transaction and observes the uncommitted rename via SQL.
```

### Example 5: Modular monolith with multiple independently configured `DbContext`s sharing one local transaction

```csharp
var connectionString = builder.Configuration.GetConnectionString("MonolithSql")!;

// 1. Register scoped shared DbConnection factory for the shared database
builder.Services.AddEntityFrameworkSharedConnection(_ => new SqlConnection(connectionString));

// 2. Each module registers its own independent DbContext, entities, configurations, and migrations
builder.Services.AddTransactionalDbContext<OrdersDbContext>((sp, connection, options) =>
    options.UseSqlServer(connection, sql => sql.EnableRetryOnFailure()));

builder.Services.AddTransactionalDbContext<InventoryDbContext>((sp, connection, options) =>
    options.UseSqlServer(connection, sql => sql.EnableRetryOnFailure()));

// 3. Wire messaging + EF transaction adapter (works identically for single- or multi-DbContext handlers)
builder.Services
    .AddMessages()
    .AddCommands()
    .AddQueries()
    .AddEvents()
    .AddTransactionalMessaging()
    .AddEntityFrameworkMessageTransactions();

// OrdersDbContext and InventoryDbContext remain normal EF Core DbContext classes with separate migrations!
// Handlers inject only OrdersDbContext or InventoryDbContext — zero NEvo transaction coordinator references.
```

### Example 6: Synchronous `CreateOrderCommand -> OrderCreatedEvent -> ReserveInventoryCommand -> InventoryReservedEvent -> GetAvailableInventoryQuery` chain

```csharp
// Orders module
public record CreateOrderCommand(Guid OrderId, Guid ProductId, int Quantity) : Command;
public record OrderCreatedEvent(Guid OrderId, Guid ProductId, int Quantity) : Event;

public class CreateOrderHandler(OrdersDbContext ordersDb, IEventPublisher events)
    : ICommandHandler<CreateOrderCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        CreateOrderCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        ordersDb.Orders.Add(new Order(cmd.OrderId, cmd.ProductId, cmd.Quantity));
        // Automatic pre-nested-dispatch checkpoint flushes OrdersDbContext before OrderCreatedEvent runs
        return await events.PublishAsync(new OrderCreatedEvent(cmd.OrderId, cmd.ProductId, cmd.Quantity), ct);
    }
}

// Inventory module (separate DbContext, lazily resolved and auto-enlisted in the same DbTransaction)
public record ReserveInventoryCommand(Guid OrderId, Guid ProductId, int Quantity) : Command;
public record InventoryReservedEvent(Guid ProductId, int ReservedQuantity) : Event;
public record GetAvailableInventoryQuery(Guid ProductId) : Query<int>;

public class OrderCreatedInventoryHandler(ICommandDispatcher commands) : IEventHandler<OrderCreatedEvent>
{
    public Task<Either<Exception, Unit>> HandleAsync(OrderCreatedEvent ev, IMessageContext ctx, CancellationToken ct)
        => commands.DispatchAsync(new ReserveInventoryCommand(ev.OrderId, ev.ProductId, ev.Quantity), ct);
}

public class ReserveInventoryHandler(InventoryDbContext inventoryDb, IEventPublisher events)
    : ICommandHandler<ReserveInventoryCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        ReserveInventoryCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        var stock = await inventoryDb.StockItems.SingleAsync(x => x.ProductId == cmd.ProductId, ct);
        if (stock.Available < cmd.Quantity)
            return new InvalidOperationException("Insufficient inventory."); // Marks shared tx RollbackOnly!

        stock.Reserve(cmd.Quantity);
        return await events.PublishAsync(new InventoryReservedEvent(cmd.ProductId, cmd.Quantity), ct);
    }
}

public class InventoryReservedHandler(IQueryDispatcher queries) : IEventHandler<InventoryReservedEvent>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        InventoryReservedEvent ev, IMessageContext ctx, CancellationToken ct)
    {
        // Pre-dispatch checkpoint flushed InventoryDbContext; Query joins tx (Supports) and sees updated stock
        var remaining = await queries.DispatchAsync(new GetAvailableInventoryQuery(ev.ProductId), ct);
        return remaining.Map(_ => Unit.Default);
    }
}
// Behavior: Single DbTransaction owned by CreateOrderCommand. OrdersDbContext and InventoryDbContext
// commit atomically in one CommitAsync, or roll back completely together if any step fails.
```

### Example 7: Sequential events participating in one transaction

```csharp
// Sequential is the default EventExecutionMode; default propagation is Required
builder.Services
    .AddEvents(e => e.DefaultExecutionMode = EventExecutionMode.Sequential)
    .AddTransactionalMessaging(tx => tx.DefaultSequentialEventPropagation = TransactionPropagation.Required);

// Both handlers share the active transaction in order. If Handler 1 fails, the shared transaction
// becomes RollbackOnly and Handler 2 is short-circuited (never invoked against the doomed transaction).
// DefaultSequentialEventPropagation applies to the event's message boundary only. Handlers without an explicit
// policy use the baseline Supports: they join whatever the event left active, and run non-transactionally
// when the event is [Transactional(TransactionPropagation.Suppress)].
```

### Example 8: Parallel event handlers with isolated execution scopes and optional independent transactions

```csharp
// Registration: AnalyticsDbContext is enlisted on the "Analytics" store so RequiresNew can checkpoint & commit it
builder.Services.AddDbContext<AnalyticsDbContext>(opts => opts.UseSqlServer(analyticsConnString));
builder.Services.AddEntityFrameworkMessageTransactions(ef => ef.AddDbContext<AnalyticsDbContext>("Analytics"));

// Configure parallel execution explicitly (independent of transactions)
[EventExecution(EventExecutionMode.Parallel)]
public record OrderShippedEvent(Guid OrderId) : Event;

// Default parallel handler: isolated DI scope, NO transaction (Suppress)
public class SendShippingEmailHandler(IEmailSender email) : IEventHandler<OrderShippedEvent>
{
    public async Task<Either<Exception, Unit>> HandleAsync(OrderShippedEvent ev, IMessageContext ctx, CancellationToken ct)
    {
        await email.SendShippedAsync(ev.OrderId, ct);
        return Unit.Default;
    }
}

// Opt-in independent transaction for a specific parallel handler (isolated DI scope + own DbContext + own tx)
[Transactional(TransactionPropagation.RequiresNew, StoreKey = "Analytics")]
public class UpdateAnalyticsProjectionHandler(AnalyticsDbContext db) : IEventHandler<OrderShippedEvent>
{
    public Task<Either<Exception, Unit>> HandleAsync(OrderShippedEvent ev, IMessageContext ctx, CancellationToken ct)
    {
        db.ShipmentStats.Add(new ShipmentStat(ev.OrderId, DateTime.UtcNow));
        return UnitExt.DefaultEitherTask; // Flushed at pre-commit checkpoint & committed in its own independent tx
    }
}
// Note: Or configure globally: tx.DefaultParallelEventHandlerPropagation = TransactionPropagation.RequiresNew.
// Each handler runs with its own AsyncServiceScope, cloned MessageContextHeaders (preserving CorrelationId),
// own DbContext, and own handler-level Inbox. Requesting Required/Supports here fails fast with TransactionGuaranteeException.
```

### Example 9: Explicit transaction suppression

```csharp
// Registration: TelemetryDbContext is a normal EF DbContext (not enlisted in managed transactions)
builder.Services.AddDbContext<TelemetryDbContext>(opts => opts.UseSqlServer(telemetryConnString));

[Transactional(TransactionPropagation.Suppress)]
public record RecordDiagnosticTelemetryCommand(string EventName) : Command;

public class RecordDiagnosticTelemetryHandler(TelemetryDbContext db)
    : ICommandHandler<RecordDiagnosticTelemetryCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        RecordDiagnosticTelemetryCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        // Runs in an isolated DI scope outside any outer transaction (cannot reuse outer enlisted DbContext).
        // Outside a managed transaction, consumer calls SaveChangesAsync explicitly (normal EF Core behavior).
        db.Diagnostics.Add(new DiagnosticEntry(cmd.EventName));
        await db.SaveChangesAsync(ct);
        return Unit.Default;
    }
}
// Behavior: No transaction is created or joined; writes auto-commit independently of any outer transaction.
// No pre-dispatch checkpoint runs on the outer transaction before dispatching a Suppress operation.
```

### Example 10: Explicit independent transaction creation (`RequiresNew`)

```csharp
// Registration: AuditDbContext registered on the "Audit" store (or as a shared-connection module DbContext
// via AddTransactionalDbContext<AuditDbContext>(...)) so RequiresNew opens & checkpoints its transaction.
builder.Services.AddDbContext<AuditDbContext>(opts => opts.UseSqlServer(auditConnString));
builder.Services.AddEntityFrameworkMessageTransactions(ef => ef.AddDbContext<AuditDbContext>("Audit"));

[Transactional(TransactionPropagation.RequiresNew, StoreKey = "Audit")]
public class WriteSecurityAuditHandler(AuditDbContext auditDb) : IEventHandler<OrderCreatedEvent>
{
    public Task<Either<Exception, Unit>> HandleAsync(
        OrderCreatedEvent ev, IMessageContext ctx, CancellationToken ct)
    {
        auditDb.AuditEntries.Add(new AuditEntry("OrderCreated", ev.OrderId));
        return UnitExt.DefaultEitherTask; // Flushed at pre-commit checkpoint & committed in its own independent tx
    }
}
// Behavior: Executes in an isolated DI scope with its own DbConnection and DbTransaction.
// - If WriteSecurityAuditHandler commits and the outer CreateOrderCommand later fails, the audit entry REMAINS committed.
// - If WriteSecurityAuditHandler fails, only its inner tx rolls back. Its failure reaches the publisher as
//   IsolatedHandlerException inside the event's AggregateException and does NOT mark the outer tx RollbackOnly;
//   sibling handlers still run. If a shared sibling handler also fails, the outer tx IS marked RollbackOnly.
// - If OrderCreatedEvent is the root (no outer transaction), its own shared transaction still rolls back on Left.
// - No pre-dispatch checkpoint runs on the outer transaction before dispatching RequiresNew.

// The publisher decides (non-binding sketch):
var published = await publisher.PublishAsync(new OrderCreatedEvent(order.Id), ct);
return published.Match(
    Right: _ => Either<Exception, Unit>.Right(Unit.Default),
    Left: ex => ex is AggregateException agg && agg.InnerExceptions.All(e => e is IsolatedHandlerException)
        ? Either<Exception, Unit>.Right(Unit.Default) // tolerate audit failure: the order commits
        : Either<Exception, Unit>.Left(ex));  // anything else fails the command
```

### Example 11: Atomic business-state, inbox, and outbox persistence

```csharp
// Registration order between AddTransactionalMessaging, AddInbox, and AddOutbox does not matter!
builder.Services
    .AddMessages()
    .AddCommands()
    .AddEvents()
    .AddInbox()                                      // Stage 600 (msg) & 400 (handler), strictly inside Transaction
    .AddOutbox()                                     // OutboxMessagePublishStrategy for [ExternalMessage] events
    .AddTransactionalMessaging()                     // Stage 500 (msg) & 300 (handler)
    .AddEntityFrameworkMessageTransactions<OrdersDbContext>()
    .AddEntityFrameworkInbox<OrdersDbContext>()      // TryAddScoped defaults
    .AddEntityFrameworkOutbox<OrdersDbContext>();    // TryAddScoped defaults

[ExternalMessage]
public record OrderPlacedIntegrationEvent(Guid OrderId) : Event;

public class PlaceOrderHandler(OrdersDbContext db, IEventPublisher events)
    : ICommandHandler<PlaceOrderCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        PlaceOrderCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        db.Orders.Add(new Order(cmd.OrderId));
        // OutboxMessagePublishStrategy stages OrderPlacedIntegrationEvent + serialized MessageContextHeaders
        // in OrdersDbContext (participating in the active transaction — no external broker call inside tx).
        return await events.PublishAsync(new OrderPlacedIntegrationEvent(cmd.OrderId), ct);
    }
}
// Behavior: Order row, InboxProcessedMessage row, and OutboxMessage row (with full JSON Headers)
// commit atomically in one local transaction, or roll back completely together on failure.
```

### Example 12: Explicit `SaveChangesAsync` inside a managed transaction

```csharp
// Registration: builder.Services.AddEntityFrameworkMessageTransactions<BillingDbContext>(); (or AddTransactionalDbContext)
public class CreateInvoiceHandler(BillingDbContext db) : ICommandHandler<CreateInvoiceCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        CreateInvoiceCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        var invoice = new Invoice(cmd.OrderId);
        db.Invoices.Add(invoice);

        // Explicit flush inside the open DbTransaction to obtain DB-generated identity (does NOT commit!)
        await db.SaveChangesAsync(ct);

        db.InvoiceLines.Add(new InvoiceLine(invoice.DbGeneratedId, cmd.Amount));
        return Unit.Default;
        // Pre-commit checkpoint flushes InvoiceLines; if a later step fails, BOTH Invoice and InvoiceLines roll back.
    }
}
```

### Example 13: Automatic persistence checkpoints & explicit read-your-own-writes limits

```csharp
// Registration: builder.Services.AddEntityFrameworkMessageTransactions<LedgerDbContext>(); (or AddTransactionalDbContext)
public class TransferFundsHandler(LedgerDbContext db, IQueryDispatcher queries)
    : ICommandHandler<TransferFundsCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        TransferFundsCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        db.Entries.Add(new LedgerEntry(cmd.AccountId, -cmd.Amount));

        // Automatic pre-nested-dispatch checkpoint flushes LedgerDbContext before GetBalanceQuery runs.
        // GetBalanceQuery (Supports) uses AsNoTracking() SQL aggregation and observes the flushed debit.
        var balance = await queries.DispatchAsync(new GetAccountBalanceQuery(cmd.AccountId), ct);

        return balance.Bind<Unit>(current =>
            current < 0
                ? Either<Exception, Unit>.Left(new InvalidOperationException("Insufficient funds.")) // Rolls back the flushed debit!
                : Either<Exception, Unit>.Right(Unit.Default));
    }
}
// Documented limit: If a DbContext already tracked an entity before another DbContext updated the same
// row, FindAsync/tracking queries return the previously tracked instance unless reloaded or AsNoTracking() is used.
```

### Example 14: Explicit opt-in transaction retry policies

```csharp
// Configure global retry options (still disabled by default — opt-in per message/handler)
builder.Services.AddTransactionalMessaging(tx =>
{
    tx.DefaultRetryMode = TransactionRetryMode.Disabled; // Safe default: never blindly replay handlers
    tx.Retry.MaxRetryAttempts = 3;
    tx.Retry.BaseDelay = TimeSpan.FromMilliseconds(100);
    tx.Retry.UseJitter = true;
    tx.Retry.RetryOnConcurrencyConflict = false;
});

// Explicitly opt in an idempotent, pure-DB transactional command to full-transaction retry
[Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Enabled)]
public record RecalculateStockTotalsCommand(Guid WarehouseId) : Command;

// Behavior:
// - Each retry attempt creates a fresh AsyncServiceScope, fresh DbConnection, fresh DbTransaction,
//   fresh DbContext instances, and a fresh cloned child IMessageContext.
// - Retries ONLY on ConfirmedRolledBack transient infrastructure failures (e.g., DbException.IsTransient).
// - NEVER retries business Left errors, OperationCanceledException, or TransactionCommitOutcomeUncertainException.
```

### Example 15: Transactional failure propagation through `Either`

```csharp
// Swallowed nested failure still enforces strict AbortOnly:
public record ProcessOrderCommand(Guid OrderId, Guid ProductId, int Quantity) : Command;

public class OuterOrderHandler(OrdersDbContext db, ICommandDispatcher commands)
    : ICommandHandler<ProcessOrderCommand>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        ProcessOrderCommand cmd, IMessageContext ctx, CancellationToken ct)
    {
        db.Orders.Add(new Order(cmd.OrderId, cmd.ProductId, cmd.Quantity));

        var innerResult = await commands.DispatchAsync(
            new ReserveInventoryCommand(cmd.OrderId, cmd.ProductId, cmd.Quantity), ct);
        // Even if the outer handler ignores innerResult.IsLeft and returns Right:
        return Unit.Default;
    }
}

// Caller receives Left(TransactionAbortedException) — NOT Right — and OrdersDbContext changes are rolled back!
var result = await commandDispatcher.DispatchAsync(new ProcessOrderCommand(orderId, productId, quantity), ct);

result.Match(
    Right: _ => Results.Ok(),
    Left: ex => ex switch
    {
        TransactionCommitOutcomeUncertainException uncertain =>
            // Commit may have succeeded on DB; surface 503/manual reconciliation signal, do NOT blindly retry
            Results.Problem(statusCode: 503, title: $"Commit outcome uncertain (Tx {uncertain.TransactionId})."),
        TransactionAbortedException aborted =>
            Results.Problem(statusCode: 409, title: $"Transaction rolled back: {aborted.InnerException?.Message}"),
        TransactionGuaranteeException guarantee =>
            Results.Problem(statusCode: 500, title: $"Transactional boundary violation: {guarantee.Message}"),
        DuplicateMessageProcessingException =>
            Results.Ok(), // Idempotent duplicate delivery race cleanly rolled back
        OperationCanceledException =>
            Results.StatusCode(499),
        _ =>
            Results.Problem(statusCode: 500, title: ex.Message)
    });
```

---

## Compatibility & migration notes

All breaking changes below are explicitly approved in principle by `overview.md` and governed by `decisions.md`:

| Legacy API / behavior | New API / behavior | Migration action |
|---|---|---|
| `TransactionScopeMessageProcessingMiddleware` | `TransactionMessageProcessingMiddleware`, `TransactionHandlerMiddleware`, `TransactionRetryMessageProcessingMiddleware` via `AddTransactionalMessaging()` + `AddEntityFrameworkMessageTransactions<TDbContext>()` | Replace manual `AddMessageProcessingMiddleware<TransactionScopeMessageProcessingMiddleware>()` with `AddTransactionalMessaging()` and EF provider registration. Remove `settings.DisableRetry = true` from Aspire SQL Server DbContext calls. |
| `ThreadingOptions` & `context.GetThreadingOptions().ForceSingleThread()` | `EventProcessingOptions` (`EventExecutionMode.Sequential` default, `[EventExecution(EventExecutionMode.Parallel)]`) | Remove any `ForceSingleThread()` calls; configure parallel events explicitly via `AddEvents(...)` or `[EventExecution]`. |
| Manual `AddMessageProcessingMiddleware<InboxMessageProcessingMiddleware>()` + `AddMessageProcessingHandlerMiddleware<InboxMessageProcessingMiddleware>()` | `services.AddInbox(options => ...)` | Replace manual middleware calls with `AddInbox()`. |
| `NEvo.Messaging.EntityFramework.IDbContext` | `NEvo.EntityFramework.IDbContext` (adds `Database` and `ChangeTracker`) | Update `using` imports if referenced directly (`IInboxDbContext`/`IOutboxDbContext` inherit it automatically; all `DbContext` subclasses satisfy it with zero code change). |
| `IMessageInbox` sync `IsAlreadyProcessed` & `Task<Unit> RegisterProcessedAsync` | Async `Task<Either<Exception, bool>> IsAlreadyProcessedAsync(..., CancellationToken)` and `Task<Either<Exception, Unit>> RegisterProcessedAsync(..., CancellationToken)` | Update custom `IMessageInbox` implementations and callers/tests to async + `Either` + `CancellationToken`. |
| `IMessageOutbox` (`IAsyncEnumerable<MessageEnvelopeDto>`, `Task<Unit>`) | `Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>> GetMessagesToPublishAsync(int, int?, CancellationToken)` and `Task<Either<Exception, Unit>> SaveMessageAsync(MessageEnvelopeDto, CancellationToken)` | Update custom `IMessageOutbox` implementations and callers. Add `AddEntityFrameworkOutbox<TDbContext>()` where previously registered manually. |
| `NEvo.Messaging.EntityFramework.Configurations.ServiceCollectionExtensions` | `NEvo.Messaging.EntityFramework.Configurations.ModelBuilderExtensions` (same extension method names `ApplyInboxConfiguration` / `ApplyOutboxConfiguration`) | No source change needed for standard extension method call sites; update only if invoked statically by class name. |
| SQL Server `.IsClustered(...)` in `InboxEntityTypeConfiguration` / `OutboxEntityTypeConfiguration` & `Headers` max length `1024` | Provider-agnostic relational mappings; unbounded `Headers` | Existing SQL Server apps wanting custom clustered indexes can configure them in their own `DbContext.OnModelCreating` after calling `ApplyInboxConfiguration()` / `ApplyOutboxConfiguration()`. |
| `TransactionExecutionContext` public (interim implementation) | `internal` (R7.3) | Read the active transaction via `context.GetTransactionContext()`. |
| `ResolvedTransactionPolicy.RetryMode` default `Disabled` (interim implementation) | Default `Default`; explicit `Disabled` overrides `DefaultRetryMode` (R7.2) | Custom `IMessageTransactionPolicyContributor` implementations that meant "not specified" should leave `RetryMode` at its default. |
| `examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api/Program.cs` & `ServiceB.Api/Program.cs` | Reworked registration (`AddTransactionalMessaging()`, `AddEntityFrameworkMessageTransactions<ExampleDbContext>()`, `AddInbox()`, `AddEntityFrameworkInbox<ExampleDbContext>()`, `AddEntityFrameworkOutbox<ExampleDbContext>()`, Aspire 9.0.0 without `DisableRetry = true`) | Updated as part of delivery tasks. |
