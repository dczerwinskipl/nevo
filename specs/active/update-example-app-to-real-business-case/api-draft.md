# Public API draft

Additions to the framework for Model E. **The owner approves this draft before implementation** (C1). Nothing existing is removed. Changes for existing applications are under
[Compatibility](#compatibility--migration-notes).

| # | Capability | Solves |
|---|---|---|
| 1 | Refusals with their own status and code | F11, R8 |
| 2 | Queries over REST | F9, F10, R7 |
| 3 | Delivery of the outbox | F1 to F8, R6 |
| 4 | Migration of the outbox table | D8 |

## Package placement & dependencies

| Package | New public types |
|---|---|
| `NEvo.Messaging` | `MessageRefusedException`, `MessageReceiverUnavailableException`, `EventWithoutReceiverException`, `IOutboxDeliveryStore`, `OutboxDelivery`, `IOutboxTransport`, `OutboxDeliveryOptions` |
| `NEvo.Messaging.Cqrs` | `QueryDispatchStrategyConfiguration`; a second constructor of `QueryDispatcher` |
| `NEvo.Messaging.Web` | `MessagesEndpointOptions`, `AddRestEventReceiver`; an overload of `MapMessagesEndpoints` |
| `NEvo.Web` | `HttpResponseException`; overloads with a `CancellationToken` |
| `NEvo.Messaging.EntityFramework` | `AddEntityFrameworkOutboxDelivery`, `UpgradeNevoOutbox`; new properties of `OutboxMessage` |

**No new project, package or project reference.** The hosted worker is internal in `NEvo.Messaging.EntityFramework`, which already has the hosting abstractions through
`NEvo.EntityFramework` (read). The delivery logic itself is internal in `NEvo.Messaging` and knows neither hosting nor EF.

**Checked first:** `ProblemDetails`, `BackgroundService`, `TimeProvider` and the existing `IExternalMessageDispatchStrategy` are used as they are. `IPartitionProvider` stays unused; the order key
comes from the existing `PartitionKeyAttribute`.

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
public sealed record OutboxDelivery(MessageEnvelopeDto Message, string Receiver, int Attempts, Guid LeaseId, DateTime LeasedUntil);

/// <summary>The storage side. Separate from IMessageOutbox, so existing implementations of that interface still compile.</summary>
public interface IOutboxDeliveryStore
{
    /// <summary>Stores one row per receiver in the active transaction.</summary>
    Task<Either<Exception, Unit>> SaveAsync(MessageEnvelopeDto message, IReadOnlyCollection<string> receivers, CancellationToken cancellationToken = default);

    /// <summary>Takes the first undelivered event of each key and receiver. A row that cannot be read is set aside and does not stop the others.</summary>
    Task<Either<Exception, IReadOnlyList<OutboxDelivery>>> LeaseAsync(IReadOnlyCollection<string> receivers, int count, TimeSpan duration, CancellationToken cancellationToken = default);

    // Right(false): the lease has ended and the row belongs to another worker.
    Task<Either<Exception, bool>> CompleteAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> ReleaseAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default);          // not counted
    Task<Either<Exception, bool>> FailAsync(OutboxDelivery delivery, string error, DateTime? retryAt, CancellationToken cancellationToken = default);   // counted; null sets it aside

    // For an operator. Right(false): no such row was set aside.
    Task<Either<Exception, bool>> RetryFailedAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> DiscardFailedAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default);
}

/// <summary>The way to one receiver. NEvo.Messaging.Web brings REST; an application can add a broker.</summary>
public interface IOutboxTransport
{
    string Receiver { get; }

    /// <summary>Left(MessageReceiverUnavailableException): try again without counting. Any other Left counts as an attempt.</summary>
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

public class MessageReceiverUnavailableException(string receiver, Exception innerException) : Exception;
public class EventWithoutReceiverException(Type eventType) : InvalidOperationException;
```

**Order key.** A property with `[PartitionKey]` gives the key; with `Type` set, the key is `Type:value`. An event without it has no order. Two such properties are an error when publishing.

### 4. The table

`OutboxMessage` keeps its constructor and its properties. New are:

| Property | Meaning |
|---|---|
| `Receiver` | Empty for an application that delivers by itself. Part of the primary key, together with `MessageId` |
| `Order` | As before, but set by the application when the object is created, and stored in the new column `Sequence` |
| `Attempts`, `NextAttemptAt`, `LastError` | Counted failures |
| `LeaseId`, `LeasedUntil` | Who has taken the row and until when, in UTC |
| `Status` | New values `Failed` (set aside) and `Discarded` after `Created` and `Published` |

## DI registration & configuration

```csharp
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
public static MigrationBuilder UpgradeNevoOutbox(this MigrationBuilder migrationBuilder, string schema = "nEvo");
```

- The order of the calls does not matter. An own `IExternalMessagePublishStrategy` or `IOutboxDeliveryStore` that was registered first is kept.
- The host does not start when an event is routed to a receiver without a transport, when `AddRestEventReceiver` gets a type that is not an event, or when `LeaseDuration`, `BatchSize`
  or `MaxAttempts` is not positive.
- `[PrivateMessage]` events stay in process, as today.

## Error & cancellation contracts

### What an endpoint answers

| `Left` of the handler | Status | `nevoOutcome` | What the caller in another host gets |
|---|---|---|---|
| `MessageRefusedException` | **409** (new) | `refused`, with `nevoCode` | `MessageRefusedException` with the same code and message |
| `ResourceNotFoundException` | 404 | `not-found` | `ResourceNotFoundException` |
| `UnauthorizedAccessException` | 403 | `forbidden` | `HttpResponseException`: the service lacks a permission, which is not the fault of the user |
| A failure that the transaction provider calls transient, or `TimeoutException`; only at `/dispatch` | 500 | `unavailable` | `HttpResponseException` |
| Anything else | 500 | `failed` | `HttpResponseException` |

`nevoOutcome` and `nevoCode` are additional members of the problem details. An answer without `nevoOutcome` did not come from a NEvo handler and is never treated as a refusal, for
example a 404 of a wrong address.

### How the outbox reads an answer

| Result of the transport | Delivery |
|---|---|
| `Right` | Published |
| Connection error, time limit, no token, `unavailable`, or no `nevoOutcome` | `MessageReceiverUnavailableException`: released, not counted. The worker leaves this receiver alone for a growing pause |
| `failed`, `refused`, `not-found`, `forbidden` | Counted; next attempt after a growing pause; set aside after `MaxAttempts` and logged as an error |

A receiver whose database is down is recognized as `unavailable` only if the provider reports the error as transient. Otherwise the attempts count. Pauses start at one
second and double up to `MaxPause`, so with the defaults an event is set aside after about eight and a half minutes (calculated).

### Publishing

| Situation | Result |
|---|---|
| Handlers here and receivers elsewhere | Rows are stored first, then the handlers run, all in the active transaction |
| Neither handler nor receiver, **delivery registered** | `Left(EventWithoutReceiverException)` |
| Neither handler nor receiver, only `AddOutbox()` | One row with an empty receiver, as today |
| Outside a transaction | The rows are saved at once. A handler that fails afterwards does not take them back |

### Cancellation

- Publishing, dispatching and queries pass the token on. A cancelled call returns `Left(OperationCanceledException)`. Today the REST client ignores the token (read).
- A time limit of the HTTP client is not a cancellation: it returns `Left` with `TaskCanceledException`, whose cause is a `TimeoutException`. The outbox treats it as "receiver not available".
- When the host stops, the worker cancels the running call and releases its rows without the cancelled token. If that fails, the lease ends by itself.
- A call is cancelled when its lease ends. The receiver may still have handled the event, so **delivery is at least once** and the receiver needs the inbox.

### Results of queries

The result is written and read as web JSON (`JsonSerializerOptions.Web`), whatever the host configures. This is necessary: the client reads with default options today, and a result in
web JSON then arrives with empty values and without an error (run). Results have to be plain records or lists; `Option<T>` and `Either` are not supported.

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
    var unanswered = answer.Match(Right: _ => false, Left: e => e is not MessageRefusedException);
    return unanswered ? await commands.DispatchAsync(ask, ct) : answer;
}

// An event with an order key
public sealed record ReservationCancelled([property: PartitionKey(Type = "reservation")] Guid ReservationId) : Event;
```

```csharp
// The migration of an application with an outbox
protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.UpgradeNevoOutbox();
```

## Compatibility & migration notes

### Every application with an outbox needs this migration (D8)

1. Update the package and run `dotnet ef migrations add UpgradeOutbox`.
2. **Replace the generated operations on `OutboxMessages` with `UpgradeNevoOutbox()`.** On SQL Server the generated ones cannot be applied, because EF cannot remove the identity from a
   column (run: `InvalidOperationException`). The generated model snapshot stays.
3. Stop the old version before migrating. It writes to the column `Order`, which no longer exists.

`UpgradeNevoOutbox` adds the columns, copies `Order` to `Sequence`, gives waiting rows an empty receiver, and replaces the primary key and the indexes. Run on SQL Server LocalDB and SQLite:
five waiting events and a published one kept their state and order, and new events came after them. There is no way back once an event has several receivers, so `Down` is not offered.

### What changes for existing applications

| Change | Who notices |
|---|---|
| The migration | Every application with an outbox |
| `nevoOutcome` in error responses | Nobody, unless a client rejects unknown members |
| A "not found" of another host arrives as `ResourceNotFoundException` | An application that passes commands on: its endpoint now answers 404 instead of 500 |
| The REST client respects cancellation | Callers that cancel |
| `AddRestMessageDispatcher` with a query type | Until now this had no effect |

**What does not change**

- Existing exceptions keep their status, 500 included. Only the new type gives 409, so `NEvo.Iam.Web`, the admin console and the tests that expect 500 are not affected.
- `IMessageOutbox`, `IQueryDispatcher`, `IRestMessageClientService` and `IMessageBus` keep their shape.
- An application with `AddOutbox()` and its own publisher still reads one row per event with `GetMessagesToPublishAsync`; rows with a receiver are left out there. A malformed row still fails that call. It can use `LeaseAsync` with the empty
  receiver to get the lock, the status and the skipping of unreadable rows.

### Limits to document

- Published rows are not deleted. The application removes them, for example by age.
- The order has limits, see [Architecture](architecture.md#the-outbox-between-services).
- An event that was set aside holds back later events with the same key until `RetryFailedAsync` or `DiscardFailedAsync` is called.
