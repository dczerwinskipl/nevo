# Public API draft

Additions to the framework for Model E. **Approved by the owner on 2026-12-25** (C1, [decisions](decisions.md)), except number 5, which was added on 2026-12-26 and **waits for the owner's approval**. Nothing existing is removed; two attributes move to a correctly spelled namespace (D15). Changes for existing applications are under
[Compatibility](#compatibility--migration-notes).

| # | Capability | Solves |
|---|---|---|
| 1 | Refusals with their own status and code | F11, R8 |
| 2 | Queries over REST | F9, F10, R7 |
| 3 | Delivery of the outbox | F1 to F8, R6 |
| 4 | Migration of the outbox table | D8 |
| 5 | The application says which database errors are transient | Decision of the owner on the note about `SqlException` and `SqliteException` |

## Package placement & dependencies

| Package | New public types |
|---|---|
| `NEvo.Messaging` | `MessageRefusedException`, `MessageReceiverUnavailableException`, `EventWithoutReceiverException`, `IOutboxDeliveryStore`, `OutboxDelivery`, `UndeliveredEvent`, `OutboxDeliveryStatus`, `IOutboxTransport`, `OutboxDeliveryOptions`; `PartitionKeyAttribute` and `PartitionKeyTypeAttribute` in `NEvo.Messaging.Attributes` |
| `NEvo.Messaging.Cqrs` | `QueryDispatchStrategyConfiguration`; a second constructor of `QueryDispatcher` |
| `NEvo.Messaging.Web` | `MessagesEndpointOptions`, `AddRestEventReceiver`; an overload of `MapMessagesEndpoints` |
| `NEvo.Web` | `HttpResponseException`; overloads with a `CancellationToken` |
| `NEvo.Messaging.EntityFramework` | `AddEntityFrameworkOutboxDelivery`, `UpgradeNevoOutbox`; new properties of `OutboxMessage` |
| `NEvo.EntityFramework` | `EfTransactionBuilder.TreatAsTransient` (number 5) |

**No new project, package or project reference.** The hosted worker is internal in `NEvo.Messaging.EntityFramework`, which already has the hosting abstractions through
`NEvo.EntityFramework` (read). The delivery logic itself is internal in `NEvo.Messaging` and knows neither hosting nor EF; `NEvo.Messaging` gives the EF package access with
`InternalsVisibleTo`, which is new. **The worker supports only EF for now.** An own `IOutboxDeliveryStore` replaces the storage, but `AddEntityFrameworkOutboxDelivery` is the only way to get the worker.

**Checked first:** `ProblemDetails`, `BackgroundService`, `TimeProvider` and the existing `IExternalMessageDispatchStrategy` are used as they are. `IPartitionProvider` stays unused; the order key
comes from the existing `PartitionKeyAttribute`, which nothing uses today.

## Public types and interfaces

### 1. Refusals

```csharp
namespace NEvo.Messaging.Context;   // next to ResourceNotFoundException

/// <summary>An expected business "no" of a handler. NEvo.Messaging.Web maps it to 409, and a caller in another host gets the same type and code.</summary>
public class MessageRefusedException(string code, string message) : Exception(message)
{
    public string Code { get; }          // stable, for example "room.not-available"
}
```

A module may derive its own type. Over REST only `Code` and `Message` survive, so callers compare the **code**, not the derived type.

```csharp
namespace NEvo.Web.Client;

/// <summary>A response without a success status. Same message as before, plus the status and the body.</summary>
public class HttpResponseException(HttpStatusCode statusCode, string? body) : HttpRequestException
{
    public string? Body { get; }         // at most 32 KB
}
```

`HttpClientServiceBase.SendAsync`, `RestClientServiceBase.PostAsync` and `GetAsync` get overloads with a `CancellationToken`. The existing ones call them with `default`.

### 2. Queries over REST

```csharp
namespace NEvo.Messaging.Cqrs.Queries;

/// <summary>Query types that another host answers. Mirrors CommandDispatchStrategyConfiguration.</summary>
public record QueryDispatchStrategyConfiguration
{
    public HashSet<Type> ExternalTypes { get; } = [];
}
```

`IQueryDispatcher` does not change. `QueryDispatcher` uses the existing `IExternalMessageDispatchStrategy` for a type in `ExternalTypes`, otherwise it stays in process.

```csharp
namespace NEvo.Messaging.Web;

public sealed class MessagesEndpointOptions
{
    /// <summary>Lets /dispatch answer this query. Queries that are not listed are refused as today.</summary>
    /// <remarks>The host does not start when TResult, its elements or their public properties are Option or Either.</remarks>
    public MessagesEndpointOptions AcceptQuery<TQuery, TResult>() where TQuery : Query<TResult>;

    /// <summary>An event without a handler in this host is a failure instead of a silent success. Default: false, as today.</summary>
    public bool RejectEventsWithoutHandler { get; set; }
}
```

**Why queries are listed one by one:** today `/dispatch` cannot answer a query. Opening it for all of them would make data reachable in existing hosts that nobody decided to share.

### 3. Delivery of the outbox

```csharp
namespace NEvo.Messaging.Outbox;

/// <summary>One stored event on its way to one receiver, taken for a limited time.</summary>
public sealed record OutboxDelivery(MessageEnvelopeDto Message, string Receiver, int Attempts, int Deferrals, Guid LeaseId, DateTime LeasedUntil);

/// <summary>For an operator: an event that has not arrived, and why.</summary>
public sealed record UndeliveredEvent(Guid MessageId, string MessageType, string Receiver, string? Key, OutboxDeliveryStatus Status,
    int Attempts, int Deferrals, DateTime? NextAttemptAt, string? LastError, int Behind);   // Behind: later events that wait for this one

public enum OutboxDeliveryStatus { Waiting, SetAside }

/// <summary>The storage side. Separate from IMessageOutbox, so existing implementations of that interface still compile.</summary>
public interface IOutboxDeliveryStore
{
    /// <summary>Stores one row per receiver in the active transaction.</summary>
    Task<Either<Exception, Unit>> SaveAsync(MessageEnvelopeDto message, IReadOnlyCollection<string> receivers, CancellationToken cancellationToken = default);

    /// <summary>Takes the first undelivered event of each key and receiver, those with the fewest deferrals first, then in order. A row that cannot be read is set aside and does not stop the others. Outside a transaction, a failure after the first taken row returns the rows taken so far, so that no lease is lost.</summary>
    Task<Either<Exception, IReadOnlyList<OutboxDelivery>>> LeaseAsync(IReadOnlyCollection<string> receivers, int count, TimeSpan duration, CancellationToken cancellationToken = default);

    // Right(false): the lease has ended and the row belongs to another worker.
    Task<Either<Exception, bool>> CompleteAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> ReleaseAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default);          // not tried; the row is as before
    Task<Either<Exception, bool>> DeferAsync(OutboxDelivery delivery, string error, DateTime retryAt, CancellationToken cancellationToken = default);   // tried, not counted as an attempt
    Task<Either<Exception, bool>> FailAsync(OutboxDelivery delivery, string error, DateTime? retryAt, CancellationToken cancellationToken = default);   // counted; null sets it aside

    // For an operator. They work for every undelivered row, also one that still waits. Right(false): no such row, or a worker has it right now.
    Task<Either<Exception, IReadOnlyList<UndeliveredEvent>>> GetUndeliveredAsync(int count, string? receiver = null, string? key = null, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> RetryAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> DiscardAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default);
}

/// <summary>The way to one receiver. NEvo.Messaging.Web brings REST; an application can add a broker.</summary>
public interface IOutboxTransport
{
    string Receiver { get; }

    /// <summary>Left(MessageReceiverUnavailableException): deferred, not counted. Any other Left counts as an attempt.</summary>
    Task<Either<Exception, Unit>> SendAsync(MessageEnvelopeDto message, CancellationToken cancellationToken);
}

public sealed class OutboxDeliveryOptions
{
    public OutboxDeliveryOptions Route(Type eventType, params string[] receivers);     // exact type, as for commands
    public int BatchSize { get; set; } = 20;
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);
    public int MaxAttempts { get; set; } = 10;
    public TimeSpan MaxPause { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>There is no usable answer, so the same message may be sent again. In every case the receiver may still have handled it.
/// Reached: false when the way to the receiver seems broken. It only decides whether the outbox may pause the receiver.</summary>
public class MessageReceiverUnavailableException(string receiver, bool reached, Exception innerException) : Exception;
public class EventWithoutReceiverException(Type eventType) : InvalidOperationException;
```

**Order key.** A property with `[PartitionKey]` (`NEvo.Messaging.Attributes`, today misspelled `Attribues`) gives the key; with `Type` set, the key is `Type:value`. An event without it has no order. Two such properties are an error when publishing.

### 4. The table

`OutboxMessage` keeps its constructor and its properties. New are:

| Property | Meaning |
|---|---|
| `Receiver` | Empty for an application that delivers by itself. Part of the primary key, together with `MessageId` |
| `Order` | As before, but set by the application when the object is created, and stored in the new column `Sequence` |
| `Attempts` | Counted failures |
| `Deferrals` | Failures that do not count. They make the pause grow and move the row behind others |
| `NextAttemptAt`, `LastError` | For both kinds |
| `LeaseId`, `LeasedUntil` | Who has taken the row and until when, in UTC |
| `Status` | New values `Failed` (set aside) and `Discarded` after `Created` and `Published` |

### 5. Which database errors are transient

```csharp
namespace NEvo.EntityFramework.Transactions;

public sealed class EfTransactionBuilder   // existing
{
    /// <summary>Also calls a database error transient when the rule says so. Several rules can be added; one yes is enough.</summary>
    public EfTransactionBuilder TreatAsTransient(Func<DbException, bool> rule);
}

// In the application, which knows its provider
services.AddEntityFrameworkTransactions(b => b.TreatAsTransient(e => e is SqlException { Number: 1205 or 4060 or -2 } or SqlException { Class: >= 20 }));
services.AddEntityFrameworkTransactions(b => b.TreatAsTransient(e => e is SqliteException { SqliteErrorCode: 5 or 6 }));
```

- `SqlException` and `SqliteException` never set `IsTransient`, so without a rule nearly every error of the two databases counts as permanent. The framework gets no reference to a provider.
- **One rule covers both places** that ask the `ITransactionProvider`: the answer of `/dispatch` and the retry of transactions, which stays off by default.
- **EF Core hides these errors on SQL Server.** For an error that it calls transient itself, it throws a plain `InvalidOperationException` with the `SqlException` inside. NEvo never treats an
  `InvalidOperationException` as transient, neither in `EfTransactionProvider` nor in the engine of `NEvo.Transactions`. So a rule alone would change nothing. Run on LocalDB:

  | Error | What arrives |
  |---|---|
  | Database missing (4060) | `InvalidOperationException` -> `SqlException` |
  | Deadlock (1205) with `SaveChanges` | `InvalidOperationException` -> `DbUpdateException` -> `SqlException` |
  | Deadlock (1205) with `ExecuteUpdate` | `InvalidOperationException` -> `SqlException` |
  | SQLite database locked (5) | `SqliteException`, or inside a `DbUpdateException` |

  Therefore both places look through an exception that is **exactly** `InvalidOperationException` when a `DbException` is among its causes, and the rule decides. Every type derived from it, a cancellation, an uncertain
  commit and a `DbUpdateConcurrencyException` decide as before.
- **Without a rule nothing changes.**

## DI registration & configuration

```csharp
// NEvo.Messaging.EntityFramework, existing: now also registers IOutboxDeliveryStore. No worker, and an event without a receiver still does not fail.
public static IServiceCollection AddEntityFrameworkOutbox<TDbContext>(this IServiceCollection services) where TDbContext : DbContext, IOutboxDbContext;

// NEvo.Messaging.EntityFramework: storage, the publish strategy with receivers, and the worker. Replaces AddOutbox() + AddEntityFrameworkOutbox<T>().
public static IServiceCollection AddEntityFrameworkOutboxDelivery<TDbContext>(this IServiceCollection services, Action<OutboxDeliveryOptions>? configure = null)
    where TDbContext : DbContext, IOutboxDbContext;

// NEvo.Messaging.Web: an IOutboxTransport over REST and its routes. The name of the client is the name of the receiver.
public static IServiceCollection AddRestEventReceiver(this IServiceCollection services, Action<HttpClientServiceConfiguration> configure, params Type[] events);

// NEvo.Messaging.Web, existing: now also accepts query types.
public static IServiceCollection AddRestMessageDispatcher(this IServiceCollection services, Action<HttpClientServiceConfiguration> configure, params Type[] messages);

// NEvo.Messaging.Web
public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, Action<MessagesEndpointOptions> configure, string prefix = "/api/messages") where T : IEndpointRouteBuilder;

// NEvo.Messaging.EntityFramework, for migrations
public static MigrationBuilder UpgradeNevoOutbox(this MigrationBuilder migrationBuilder, string schema = "nEvo", bool clusteredByOrder = false);
```

- The order of the calls does not matter. An own `IExternalMessagePublishStrategy` or `IOutboxDeliveryStore` that was registered first is kept.
- The host does not start when an event is routed to a receiver without a transport, when `AddRestEventReceiver` gets a type that is not an event, when `LeaseDuration`, `BatchSize`
  or `MaxAttempts` is not positive, or when the primary key of `OutboxMessage` in the model is not `MessageId` and `Receiver`.
- `[PrivateMessage]` events stay in process, as today.

## Error & cancellation contracts

### What an endpoint answers

| `Left` of a command or query | Status | `nevoOutcome` | What the caller in another host gets |
|---|---|---|---|
| `MessageRefusedException` | **409** (new) | `refused`, with `nevoCode` | `MessageRefusedException` with the same code and message |
| `ResourceNotFoundException` | 404 | `not-found` | `ResourceNotFoundException` |
| `UnauthorizedAccessException` | 403 | `forbidden` | `HttpResponseException`: the service lacks a permission, which is not the fault of the user |
| A transient failure; only at `/dispatch` | 500 | `unavailable` | `MessageReceiverUnavailableException` |
| Anything else | 500 | `failed` | `HttpResponseException` |

`nevoOutcome` and `nevoCode` are additional members of the problem details. An answer without `nevoOutcome` did not come from a NEvo handler and is never treated as a refusal, for
example a 404 of a wrong address.

**Events have only two outcomes, both with 500: `unavailable` and `failed`.** Handlers of an event always return their errors inside an `AggregateException`, so the types above would never
match. `/dispatch` reads such an error like this:

1. It takes the single errors out of every `AggregateException`, and the cause out of every `IsolatedHandlerException`.
2. The outcome is `unavailable` only if **every** single error is transient. Otherwise it is `failed`.

An error is **transient** when it or one of its causes is a `TimeoutException` or a `DbException` with `IsTransient`, or when the `ITransactionProvider` of the request says so. The provider may be
missing. It is asked with the state `RolledBack`, because processing has ended before the endpoint looks at the error. An error with a cancellation or an uncertain commit among its causes is not
transient. With [rules of the application](#5-which-database-errors-are-transient) the provider also knows the errors of SQL Server and SQLite.

**`MessageReceiverUnavailableException` is always transient.** It is checked before its causes, which can be a cancellation or a connection error. So when a handler calls a third host that is down, the event waits
instead of being set aside.

**`/dispatch` answers every exception**, also one thrown outside a handler, and logs it. Only an aborted request gets no answer.

| Run behind a `/dispatch` with this rule, with and without a transaction provider | Outcome |
|---|---|
| Time limit; two parallel handlers with a time limit; an isolated handler with a time limit (only with a provider) | `unavailable` |
| Parallel handlers: a time limit and a refusal, in either order | `failed` |
| Not found, refused, thrown exception, unknown message type | `failed` |

In a transaction, sequential handlers stop at the first error, so only that one is seen. If it is transient, the event comes again and the next error shows then.

### How the caller reads an answer

The outbox and the dispatcher for commands and queries use the same table. The former error is the `InnerException`.

**What happened decides, not the type of the exception.** Every error while sending that leaves no response becomes `MessageReceiverUnavailableException`, except a cancellation by the caller. This includes
`TimeoutRejectedException` and `BrokenCircuitException` of the resilience handler in `ServiceDefaults`, which `NEvo.Web` cannot name without a new package (C3). `Reached` is false for an `HttpRequestException`
without a response and when no token could be obtained. It is true for a time limit and for every type that is not known: a wrong guess then costs some calls, but never pauses a receiver.

**An error answer of the token endpoint is not an answer of the receiver.** Both come through the same `HttpClientServiceBase`, so a 400 of the token endpoint (`invalid_client`) would look like a 400 of the
receiver and be counted. Therefore `HttpClientServiceBase` puts every error from creating or authenticating the client, that is before the message is sent, into a plain `HttpRequestException` without a
status, with the former error inside. A cancellation by the caller stays as it is. By the rule above this means `Reached` = false, not counted. No new public type is needed.

| Group | Answer | Result | Delivery of an event |
|---|---|---|---|
| **Not reached** | Connection error, no token, or **without `nevoOutcome`**: 3xx, 401, 403, 404, 405, 408, 429, 502, 503, 504 | `MessageReceiverUnavailableException`, `Reached` = false | Deferred, not counted. May pause the receiver |
| **No result** | `unavailable`, a time limit, or another 5xx without `nevoOutcome` | `MessageReceiverUnavailableException`, `Reached` = true | Deferred, not counted. Never pauses the receiver |
| **Not accepted** | Another 4xx without `nevoOutcome`, for example 400, 413, 415 | `HttpResponseException` | Counted |
| **Handled with an error** | `failed`, `refused`, `not-found`, `forbidden` | As in the table above | Counted |

- **Counted:** next attempt after a growing pause. After `MaxAttempts` the row is set aside and logged as an error.
- **Deferred:** only this event, and later ones with its key, wait for a growing pause. There is no limit, but every deferral is stored with its error, and `GetUndeliveredAsync` shows it.
- **The stored error says why:** when the answer has a problem `detail`, `LastError` contains it, cut to 1,000 characters. This is only for the outbox. The error that a caller of a command or query gets stays the same.
- **A receiver is paused** only after **three different events** in a row were not reached, without a success between them. The pause grows until an event arrives. The rows that the worker
  still holds are released.
- **Rows with the fewest deferrals come first.** Without this, a few bad events would take every try after a pause.
- Each receiver has its own loop, so a slow one does not delay the others.

Pauses start at one second and double up to `MaxPause`, so with the defaults an event is set aside after about eight and a half minutes (calculated). A receiver whose database is down is
recognized only if the error is transient by the rule above, which for SQL Server and SQLite needs a rule of the application. Otherwise the attempts count.

**Run on SQLite and SQL Server LocalDB**, two workers, one receiver. Six bad events came first: four not reached, one `unavailable`, one 413. Behind them were 40 healthy events with other keys.

| Rule | Healthy events delivered in 6 seconds |
|---|---|
| Former draft: every uncounted failure pauses the receiver | **0 of 40** |
| This draft | 40 of 40, in order; the 413 set aside, the other five deferred |

After an operator discarded a deferred event and the one that was set aside, the events behind them arrived. When the receiver was then really down, two workers made 12 to 13 calls in 2.5 seconds
(pauses were shortened to at most 0.5 seconds), and everything healthy arrived afterwards.

### Publishing

| Situation | Result |
|---|---|
| Handlers here and receivers elsewhere | Rows are stored first, then the handlers run. Rows and handlers that **join** the active transaction commit or roll back together |
| Parallel or isolated handlers here | They commit on their own, as today. Their work stays when the rows are rolled back, and they may run again when the publisher repeats |
| Neither handler nor receiver, **delivery registered** | `Left(EventWithoutReceiverException)` |
| Neither handler nor receiver, only `AddOutbox()` | One row with an empty receiver, as today |
| Outside a transaction | The rows are saved at once. A handler that fails afterwards does not take them back |

### Cancellation

- Publishing, dispatching and queries pass the token on. A cancelled call returns `Left(OperationCanceledException)`. Today the REST client ignores the token (read).
- **Getting a token cannot be cancelled.** `IAuthenticationStrategy` and `IHttpClientServiceFactory` take no `CancellationToken`, and this draft does not change them. The token client therefore needs a time limit of its
  own (`HttpClient.Timeout`), because the limit of the client for the message does not cover it. Callers that need a token at the same moment share one request and its result.
- A time limit of the HTTP client is not a cancellation: it returns `Left(MessageReceiverUnavailableException)`. The `TaskCanceledException` is inside.
- When the host stops, the worker cancels the running call and releases its rows without the cancelled token. If that fails, the lease ends by itself.
- A call is cancelled when its lease ends. The receiver may still have handled the event, so **delivery is at least once** and the receiver needs the inbox.

### Results of queries

The result is written and read as web JSON (`JsonSerializerOptions.Web`), whatever the host configures. This is necessary: the client reads with default options today, and a result in
web JSON then arrives with empty values and without an error (run). Results have to be plain records or lists.

- **`Option` and `Either` are refused by `AcceptQuery` when the host starts**: as the result, as its elements, or as public properties of either. So the difference shows before the first call.
- **`null` is not a result**, in either setup: LanguageExt throws `ValueIsNullException` when a handler returns it as `Right` (run). Over REST the caller gets `Left`. Return an empty list or `ResourceNotFoundException`.

## Consumer usage examples

```csharp
// Reservations service: commands and a query to other services, events through the outbox
builder.Services.AddRestMessageDispatcher(o => { o.Name = "availability"; o.BaseAddress = availability; },
    typeof(HoldRoom), typeof(ConfirmClaim), typeof(ReleaseHold));
builder.Services.AddRestMessageDispatcher(o => { o.Name = "rooms"; o.BaseAddress = rooms; }, typeof(GetRoomNames));

builder.Services.AddEntityFrameworkOutboxDelivery<MessagingDbContext>();
builder.Services.AddRestEventReceiver(o => { o.Name = "availability"; o.BaseAddress = availability; },
    typeof(ReservationCancelled), typeof(PeriodGivenUp));

// RoomManagement service: what other services may ask
app.MapMessagesEndpoints(o => o.AcceptQuery<GetRoomNames, IReadOnlyList<RoomName>>()).RequirePermission<CallRoomManagement>();

// Availability service
app.MapMessagesEndpoints(o => o.RejectEventsWithoutHandler = true).RequirePermission<CallAvailability>();
```

```csharp
// The same handler in both setups
public async Task<Either<Exception, Unit>> HandleAsync(ConfirmReservation command, IMessageContext context, CancellationToken ct)
{
    // ... change and save the reservation ...
    var ask = new ConfirmClaim(reservation.HoldId);
    var answer = await commands.DispatchAsync(ask, ct);
    // Only a missing answer is worth a second call. In the monolith this never happens.
    var unanswered = answer.Match(Right: _ => false, Left: e => e is MessageReceiverUnavailableException);
    return unanswered ? await commands.DispatchAsync(ask, ct) : answer;
}

// An event with an order key; the attribute is in NEvo.Messaging.Attributes
public sealed record ReservationCancelled([property: PartitionKey(Type = "reservation")] Guid ReservationId) : Event;
```

```csharp
// The migration of an application with an outbox
protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.UpgradeNevoOutbox();

// The same with the clustered index of the guide on SQL Server
protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.UpgradeNevoOutbox(clusteredByOrder: true);
```

## Compatibility & migration notes

### Every application with an outbox needs this migration (D8)

1. **Look for `HasKey(x => x.MessageId)` on `OutboxMessage` in your own `DbContext`** and correct it as shown below. The outbox guide recommends this block today.
2. Update the package and run `dotnet ef migrations add UpgradeOutbox`.
3. **Replace the generated operations on `OutboxMessages` with `UpgradeNevoOutbox()`.** On SQL Server the generated ones cannot be applied, because EF cannot remove the identity from a
   column (run: `InvalidOperationException`). The generated model snapshot stays.
4. Stop the old version before migrating. It writes to the column `Order`, which no longer exists.

`UpgradeNevoOutbox` adds the columns, copies `Order` to `Sequence`, gives waiting rows an empty receiver, and replaces the primary key and the indexes. Run on SQL Server LocalDB and SQLite:
five waiting events and a published one kept their state and order, and new events came after them. There is no way back once an event has several receivers, so `Down` is not offered.

**With the SQL Server layout of the guide** ([inbox and outbox](../../../docs/usage/inbox-outbox.md), "To retain the previous SQL Server layout"), the old block would set the key back to `MessageId`
alone. The first event for two receivers would then fail. Replace the part for the outbox, and pass `clusteredByOrder: true`:

```csharp
modelBuilder.Entity<OutboxMessage>(builder =>
{
    builder.HasKey(x => new { x.MessageId, x.Receiver }).IsClustered(false);
    builder.HasIndex(x => new { x.Status, x.Partition, x.Order }).IsClustered();
});
```

- Run on LocalDB: the table then equals the model, the five waiting rows keep their order, and one event for two receivers is saved. Without the parameter the primary key becomes the clustered one and
  the table differs from the model.
- The parameter has an effect only on SQL Server. The guide gets the corrected block. The blocks for the inbox do not change.
- A host with delivery does not start with the old key, so the mistake shows at once.

**When you move from your own publisher to the new delivery,** waiting rows have an empty receiver and the worker does not take them. Empty the outbox with the old publisher first, or set
`Receiver` of the waiting rows with SQL in the migration. The worker logs a warning for waiting rows whose receiver has no transport, also after a receiver was renamed.

### What changes for existing applications

| Change | Who notices |
|---|---|
| The migration | Every application with an outbox |
| `nevoOutcome` in error responses | Nobody, unless a client rejects unknown members |
| A "not found" of another host arrives as `ResourceNotFoundException` | An application that passes commands on: its endpoint now answers 404 instead of 500 |
| The REST client respects cancellation | Callers that cancel |
| A connection error or a time limit of another host arrives as `MessageReceiverUnavailableException`, with the former `HttpRequestException` or `TaskCanceledException` inside | An application that checks for the former types |
| An error while getting a token arrives as `HttpRequestException` with the former error inside, also for "Token was null or empty" | An application that calls `HttpClientServiceBase` itself and checks for the former types |
| `/dispatch` answers a thrown exception itself, with 500 and problem details, and logs it | An application whose own exception handler formats errors of `/dispatch` |
| `PartitionKeyAttribute` and `PartitionKeyTypeAttribute` move from `NEvo.Messaging.Attribues` to `NEvo.Messaging.Attributes` (D15) | An application that uses them: change one `using`. Nothing in this repository does |
| `AddRestMessageDispatcher` with a query type | Until now this had no effect |
| The HTTP client of `AddRestMessageDispatcher` no longer follows redirects | A host that reached its receiver through a redirect, for example from `http` to `https`: it now gets `MessageReceiverUnavailableException` with `Reached` = false. Configure the final address |
| The endpoints cut a `detail` that takes more than 24 KB of JSON to its first 4,096 characters, so that `nevoOutcome` stays inside the 32 KB that a caller reads. Also `MapCommandEndpoint`, `MapQueryEndpoint` and `NEvo.Iam.Web` | A client that reads very long error texts |
| An instance of `OAuthAuthenticationStrategy` keeps its token until shortly before it expires | An application that uses one instance for several calls: it no longer asks for a token before every message. Permissions or a client that were withdrawn have an effect only with the next token |

**What does not change**

- Existing exceptions keep their status, 500 included. Only the new type gives 409, so `NEvo.Iam.Web`, the admin console and the tests that expect 500 are not affected.
- `IMessageOutbox`, `IQueryDispatcher`, `IRestMessageClientService` and `IMessageBus` keep their shape.
- An application with `AddOutbox()` and its own publisher still reads one row per event with `GetMessagesToPublishAsync`; rows with a receiver are left out there. A malformed row still fails that call. It can use `LeaseAsync` with the empty
  receiver to get the lock, the status and the skipping of unreadable rows.

### Limits to document

- Published rows are not deleted. The application removes them, for example by age.
- The order has limits, see [Architecture](architecture.md#the-outbox-between-services).
- An event that was set aside holds back later events with the same key until `RetryAsync` or `DiscardAsync` is called.
- A receiver with an older NEvo sends no `nevoOutcome`, so its failures are deferred and never counted. Update receivers first.
- `OAuthAuthenticationStrategy` keeps a token in its instance until shortly before it expires. A token that the receiver rejects earlier, for example after the signing key was replaced, is still used until then. An answer without `expires_in` is not kept.
- A caller whose instance is created for every call gets a new token every time.
- Any 2xx answer counts as delivered, also one that a proxy sends.
