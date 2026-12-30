# Public API draft

New and changed public types for Model C ([decisions](decisions.md)). How the parts work together is in the [architecture](architecture.md).

| # | Capability | Package | Requirements |
|---|---|---|---|
| 1 | Domain model: domain events, aggregate root, typed ids, refusal, configuration exception | `NEvo.Ddd` (new) | R2, R18, R22 |
| 2 | Dispatch and mapping of domain events | `NEvo.Messaging.Ddd` (new) | R3, R10, R14, R20 |
| 3 | EF Core: check for forgotten events, conversion of typed ids | `NEvo.Ddd.EntityFramework` (new) | R17, R22 |
| 4 | Validators that are asked before a commit | `NEvo.Transactions` | R21 |
| 5 | Event sourcing with the same events and mapper | `NEvo.Ddd.EventSourcing` | R9, R10 |

**Evidence.** The signatures below compiled and ran in a prototype, and are now implemented in `src` and tested there, with the later refinements D21, D27, D28 and D29. The mapping methods, inheritance, the custom check and the place of `UndispatchedDomainEventsException` (D33 to D38) are new: they ran in the copy described in [Readable code](code-readability.md#evidence) and are not in `src` yet. *Run* means observed in the prototype, *read* means seen in the source, *inferred* means not tested yet.

## Package placement & dependencies

| Package | Public types | References |
|---|---|---|
| **`NEvo.Ddd`** | `IDomainEvent`, `IEntity<TId>`, `IAggregateRoot<TId>`, `IDomainEventSource`, `AggregateRoot<TId>`, `ITypedId<TSelf, TValue>`, `Refusal`, `DomainEventConfigurationException`, `UndispatchedDomainEventsException` | **None**, neither project nor package |
| **`NEvo.Messaging.Ddd`** | `IDomainEventHandler<TEvent>`, `IDomainEventDispatcher`, `IIntegrationEventMapper<TAggregate>`, `IAggregateIntegrationEventMapper<TAggregate>`, `DomainEventOptions`, `RefusalExtensions`; registration | `NEvo.Ddd`, `NEvo.Messaging` |
| **`NEvo.Ddd.EntityFramework`** | Registration; `ConvertTypedIds` | `NEvo.Ddd`, `NEvo.EntityFramework` |
| `NEvo.Transactions` | `ITransactionValidator` | Unchanged |
| `NEvo.Messaging` | None added. `DomainEventAttribute` removed | Unchanged |
| `NEvo.Ddd.EventSourcing` | `IAggregateRoot<TId>` moved out, `IProjectable<TId>` removed | Also `NEvo.Ddd`, `NEvo.Messaging.Ddd` |

**No new external package.** `NEvo.Ddd` needs less than approved: LanguageExt was allowed, but no type uses it (*run*: builds without it). The two exceptions live in `NEvo.Ddd` (D29, D37), so `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework` and a check of the application throw the same types without referencing each other.

**Internal access** (`InternalsVisibleTo`), as other NEvo packages do it already:

| From | To | For |
|---|---|---|
| `NEvo.Messaging` | `NEvo.Messaging.Ddd` | The in-process message |
| `NEvo.EntityFramework` | `NEvo.Ddd.EntityFramework` | The contexts of a transaction and the registered stores |
| `NEvo.Ddd` | `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework` | The marker that says "a check is registered" |
| `NEvo.Messaging.Ddd` | `NEvo.Ddd.EventSourcing` | Registration of the dispatcher without the rules for state-based aggregates |

## Public types and interfaces

### 1. NEvo.Ddd

```csharp
namespace NEvo.Ddd;

/// <summary>Something that happened inside one bounded context. Private to it. A plain type, usually a record.</summary>
public interface IDomainEvent;

/// <summary>An object with an identity. Optional: nothing in NEvo asks for it except IAggregateRoot.</summary>
public interface IEntity<TId> where TId : notnull
{
    TId Id { get; }
}

/// <summary>The object through which an aggregate is loaded and changed. State-based or event-sourced.</summary>
public interface IAggregateRoot<TId> : IEntity<TId> where TId : notnull;

/// <summary>Collects domain events until they are dispatched. Implement it when AggregateRoot cannot be the base class.</summary>
public interface IDomainEventSource
{
    /// <summary>The events that wait, in the order they were raised. Tests read this.</summary>
    IReadOnlyList<IDomainEvent> DomainEvents { get; }

    /// <summary>Returns the waiting events and forgets them. Called by the framework.</summary>
    IReadOnlyList<IDomainEvent> TakeDomainEvents();
}

/// <summary>Optional base class for a state-based aggregate root.</summary>
public abstract class AggregateRoot<TId> : IAggregateRoot<TId>, IDomainEventSource where TId : notnull
{
    protected AggregateRoot();           // for persistence
    protected AggregateRoot(TId id);

    public TId Id { get; private set; }

    [NotMapped]                          // from the .NET base library, so no EF Core
    public IReadOnlyList<IDomainEvent> DomainEvents { get; }

    protected void Raise(IDomainEvent domainEvent);
}

/// <summary>The contract of a strongly typed id. Its text is its plain value. Does not implement IComparable: sort in-memory collections by Value.</summary>
public interface ITypedId<TSelf, TValue> : IFormattable
    where TSelf : struct, ITypedId<TSelf, TValue>
    where TValue : notnull
{
    TValue Value { get; }
    static abstract TSelf From(TValue value);
    // IFormattable.ToString has a default implementation that returns the text of Value.
}

/// <summary>A business "no" as a value. The code is stable: callers and clients may rely on it.</summary>
public sealed record Refusal(string Code, string Message);

/// <summary>The host is set up in a way that would lose, leak or detach a domain event.</summary>
public sealed class DomainEventConfigurationException(string message) : InvalidOperationException(message);

/// <summary>An aggregate still had domain events when its transaction was about to commit. Names types, never values.</summary>
public sealed class UndispatchedDomainEventsException(string message) : InvalidOperationException(message);
```

- `TakeDomainEvents` is implemented explicitly in `AggregateRoot`, so application code does not see it by accident.
- There is no base class for entities, no equality by id, and no type for value objects, services, policies, factories, repositories or specifications (R23).

### 2. NEvo.Messaging.Ddd

```csharp
namespace NEvo.Messaging.Ddd;

/// <summary>Reacts to a domain event of its own bounded context, in the transaction of the command. Several are allowed.</summary>
public interface IDomainEventHandler<in TEvent> where TEvent : IDomainEvent
{
    Task<Either<Exception, Unit>> HandleAsync(TEvent domainEvent, IMessageContext context, CancellationToken cancellationToken);
}

/// <summary>Turns the domain events of one dispatch into integration events: none, one or several.</summary>
/// <remarks>For one domain event that becomes one integration event, a line with AddIntegrationEventMapping is enough.</remarks>
public interface IIntegrationEventMapper<TAggregate>
{
    IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised);
}

/// <summary>Turns the domain events of one dispatch into integration events using both the aggregate (after handlers ran) and all raised events. For state-based aggregates.</summary>
public interface IAggregateIntegrationEventMapper<in TAggregate> where TAggregate : IDomainEventSource
{
    IEnumerable<Event> Map(TAggregate aggregate, IReadOnlyList<IDomainEvent> raised);
}

public interface IDomainEventDispatcher
{
    /// <summary>Takes the waiting events of the aggregate, handles them, maps them and publishes the result.</summary>
    Task<Either<Exception, Unit>> DispatchAsync(IDomainEventSource aggregate, CancellationToken cancellationToken);

    /// <summary>The same for an aggregate that returns its events instead of collecting them. Event sourcing uses this.</summary>
    /// <remarks>No check can see these events. The caller must not lose them.</remarks>
    Task<Either<Exception, Unit>> DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, CancellationToken cancellationToken);
}

/// <summary>Host-wide rules for aggregates that collect their events. They do not apply to event sourcing. Configure on the host, not inside individual modules.</summary>
public sealed class DomainEventOptions
{
    /// <summary>Dispatching outside a transaction is an error. Default: true.</summary>
    public bool RequireTransaction { get; set; } = true;

    /// <summary>The host does not start without a check for forgotten events. Default: true.</summary>
    public bool RequireUndispatchedEventCheck { get; set; } = true;
}

public static class RefusalExtensions
{
    /// <summary>The refusal as an error of a message: 409 over HTTP, with the same code and message.</summary>
    public static Exception ToException(this Refusal refusal);   // MessageRefusedException
}
```

**Lookup rules**

| What | Rule |
|---|---|
| Handler | By the **exact** type of the event, as for every NEvo message. A handler for an abstract type or an interface would never run, so the host does not start (*run*) |
| Mapping | By the **exact** type of the domain event. Every mapping of that event is used, so one event can become several |
| Mapper | Every mapper is used. Each gets all events of the dispatch, also those a mapping announces |
| Inheritance | A registration for a class also serves every class derived from it, so one for `Payment` serves `CardPayment`. **They add up:** a registration for `CardPayment` never disables those of `Payment` |
| Event sourcing | The same, for the aggregate that the command names and its base classes. A class derived from it is a **state**: `EditableDocument` and `ApprovedDocument` are states of `Document`. Register for `Document`; a mapping or mapper for a state would never run, so the host does not start |
| Order | Always the same. First the mappings, in the order the events were raised; for one event those of the base class first, then the order of registration. Then the mappers, those of the base class first, then the order of registration. So a mapper's event can come **after** a mapping's event that belongs to a later domain event. When a receiver depends on the order between them, let one mapper announce both |
| Event without a handler, a mapping or a mapper | Success. It stays private |

### 3. NEvo.Ddd.EntityFramework

```csharp
namespace Microsoft.EntityFrameworkCore;

public static class TypedIdConventions
{
    /// <summary>Stores every ITypedId of the assembly as its plain value.</summary>
    public static ModelConfigurationBuilder ConvertTypedIds(this ModelConfigurationBuilder builder, Assembly assembly);
}
```

### 4. NEvo.Transactions

```csharp
namespace NEvo.Transactions.Extensibility;

/// <summary>
/// Says whether a transaction may commit. Register any number as scoped services. A validator only reads and answers: it changes no
/// data, sends nothing and calls no other system, because work it adds is neither checked nor taken back.
/// </summary>
public interface ITransactionValidator
{
    /// <summary>
    /// Runs after open changes are saved, before the commit. An error rolls back this local transaction and becomes the result of
    /// the operation.
    /// </summary>
    Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The local transaction is about to roll back: forget what this object remembers about it. This is no place to undo what other
    /// systems did; that needs a compensating message or a process of its own. Not called when the commit itself fails.
    /// </summary>
    void Abandon(ITransactionBoundary transaction) { }
}
```

| Rule | Detail |
|---|---|
| What it may do | Read and answer. It changes no data, sends nothing and calls no other system: such work is neither checked nor taken back (D38) |
| When | Once per attempt, in the scope that **opened** the transaction. An operation that only joins does not ask |
| Order | Order of registration; the first error stops the others |
| `ValidateAsync` throws | Treated as a returned error |
| `Abandon` | Called on all validators when the operation or a validator failed, before the rollback. If it throws, that is logged and the result stays. **Not** called when the commit itself fails: every validator had agreed by then |
| Rollback | Of this local transaction only. What another system has already done stays; undoing it is compensation, a message or process of the application |
| No validator registered | Nothing changes, no additional save |

### 5. NEvo.Ddd.EventSourcing

```csharp
namespace NEvo.Ddd.EventSourcing;

// Was: IAggregateEvent<TAggregate, TId>, with events that also had to derive from Event
public interface IAggregateEvent<TAggregate, TId> : IDomainEvent
    where TAggregate : IAggregateRoot<TId> where TId : notnull
{
    TId StreamId { get; }
}

// Was: (IAggregateRepository repository, IEventPublisher eventPublisher)
public class EventSourcedCommandExecutor(IAggregateRepository repository, IDomainEventDispatcher dispatcher) : IEventSourcedCommandExecutor;
```

`AddEventSourcing(...)`, `IAggregateRepository`, `IEventStreamStore` and the conventions for decision and `Apply` methods keep their signatures.

## DI registration & configuration

```csharp
// NEvo.Messaging.Ddd, namespace Microsoft.Extensions.DependencyInjection
IServiceCollection AddDomainEvents(this IServiceCollection services, Action<DomainEventOptions>? configure = null);

// One domain event becomes one integration event. Several calls for one domain event give several integration events.
IServiceCollection AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>(
    this IServiceCollection services, Func<TDomainEvent, TIntegrationEvent> map)
    where TAggregate : class
    where TDomainEvent : IDomainEvent
    where TIntegrationEvent : Event;

// The same, when the integration event needs more than the domain event carries. For aggregates that collect their events.
IServiceCollection AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>(
    this IServiceCollection services, Func<TAggregate, TDomainEvent, TIntegrationEvent> map)
    where TAggregate : class, IDomainEventSource
    where TDomainEvent : IDomainEvent
    where TIntegrationEvent : Event;

// Everything else: a class that sees all events of one dispatch.
IServiceCollection AddIntegrationEventMapper<TAggregate, TMapper>(this IServiceCollection services)
    where TAggregate : class
    where TMapper : class, IIntegrationEventMapper<TAggregate>;

// A batch mapper that also sees the aggregate (after domain event handlers ran). For aggregates that collect their events.
IServiceCollection AddAggregateIntegrationEventMapper<TAggregate, TMapper>(this IServiceCollection services)
    where TAggregate : class, IDomainEventSource
    where TMapper : class, IAggregateIntegrationEventMapper<TAggregate>;

// Your own check for undispatched events, when aggregates are not stored with EF Core.
IServiceCollection AddCustomDomainEventCheck<TValidator>(this IServiceCollection services)
    where TValidator : class, ITransactionValidator;

// NEvo.Ddd.EntityFramework, same namespace
IServiceCollection AddDomainEventCheck<TDbContext>(this IServiceCollection services) where TDbContext : DbContext;
```

| Call | When | Repeated |
|---|---|---|
| `AddDomainEvents()` | Once per module with aggregates that collect events (parameterless). Pass `configure` only from the host, because `DomainEventOptions` applies to the whole host. Not needed for event sourcing | Same options object, `configure` runs again |
| `AddIntegrationEventMapping` | Once per integration event that a domain event becomes, from any place of the module, so each slice can add its own. The form with the aggregate gets it as it is after the handlers of its events, which can be later than the event | Throws `DomainEventConfigurationException` for the same three types, also across base and derived aggregate |
| `AddIntegrationEventMapper` / `AddAggregateIntegrationEventMapper` | Once per mapper, when a result depends on several events, or one event becomes several of the same type (the aggregate-aware form also receives the post-handler aggregate for state-based aggregates). An aggregate can have any number, next to its mappings. Scoped | Throws `DomainEventConfigurationException` for the same mapper, also across base and derived aggregate |
| `AddDomainEventCheck<TDbContext>()` | Once per `DbContext` that stores aggregates which collect events. The context must take part in NEvo transactions (`AddTransactionalDbContext`). Not for pooled contexts | No effect |
| `AddCustomDomainEventCheck<TValidator>()` | Once per own check, for aggregates in another store. It covers only that store: every transactional `DbContext` that stores aggregates still needs `AddDomainEventCheck`, which startup validation enforces even when a custom check is registered (D40). The validator is scoped | No effect |
| Domain event handler | Like every handler: `services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(X)))` | – |

**Errors at start and registration.** Every mistake below throws `DomainEventConfigurationException` (from `NEvo.Ddd`, used by both `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework`). The host reports all problems of a startup group at once. Without a generic host, the first dispatch reports those of the first five startup rows (plus unchecked transactional EF Core contexts when `AddDomainEvents()` is active — D40), and event sourcing also checks its last two startup rows (events deriving from `Event`, and mappings or mappers for a state).

| Situation | Applies to |
|---|---|
| `AddIntegrationEventMapping`, `AddIntegrationEventMapper` or `AddAggregateIntegrationEventMapper` with an aggregate that is an interface, or a class implementing neither `IDomainEventSource` nor `IAggregateRoot<TId>` | All (at registration) |
| `AddIntegrationEventMapping` for a domain event that is abstract or an interface | All (at registration) |
| The same mapping (aggregate, domain event, integration event) or the same mapper of an aggregate twice; also when one is registered for a base class and one for a class derived from it | All (at registration) |
| A domain event handler asks for `RequiresNew` or `Suppress`, by attribute or with `ForHandler<T>` | All (at start) |
| An `IEventHandler<T>` handles a type that is a domain event (old form) | All (at start) |
| A handler for an abstract event or an interface | All (at start) |
| The outbox has a route for a domain event | All (at start) |
| `AddDomainEvents()` without `AddDomainEventCheck` and without `AddCustomDomainEventCheck`, unless `RequireUndispatchedEventCheck = false` | Aggregates that collect events (at start) |
| A `DbContext` in NEvo transactions stores an aggregate that collects events and has no `AddDomainEventCheck` (even when `AddCustomDomainEventCheck` is registered — D40); or it has a check but takes part in no NEvo transaction | Aggregates that collect events / hosts with `AddDomainEventCheck` (at start) |
| A decision or `Apply` method uses an event that derives from `Event` | Aggregates registered with `AddEventSourcing` (at start) |
| A mapping or mapper is registered for a class derived from an aggregate that is registered with `AddEventSourcing`, that is, for one of its states. Reported when no row above it applies | Aggregates registered with `AddEventSourcing` (at start) |

## Error & cancellation contracts

Every method returns an expected failure as `Left`. `DispatchAsync` never throws; an exception of a handler or a mapper becomes a `Left`.

| Situation | Result of the dispatch | Result of the command | HTTP |
|---|---|---|---|
| A domain event handler refuses (`MessageRefusedException`) | The same exception, not wrapped | The same | 409 |
| A domain event handler or the mapper fails | Its error, not wrapped | Its error. If the caller ignored it: `TransactionAbortedException` with the error inside | As today |
| Publishing integration events (`IEventPublisher`) fails | The publisher's error unchanged (not unwrapped, so an in-process integration handler error stays `AggregateException` as today) | The same. If the caller ignored it: `TransactionAbortedException` with the error inside | As today (500 for in-process `AggregateException`) |
| More than 32 rounds of events that cause events (within one dispatch call; a new dispatch started during in-process publishing has its own counter) | `InvalidOperationException` | The same | 500 |
| A mapping or aggregate-aware mapper asks for the aggregate, but only its events were dispatched | `DomainEventConfigurationException`, nothing published | The same | 500 |
| A mapping returns null, or a mapper returns null among its events | `DomainEventConfigurationException` that names the mapping (both event types) or the mapper; nothing published | The same | 500 |
| No transaction, for an aggregate that collects events | `DomainEventConfigurationException` | The same | 500 |
| An event that derives from `Event` | `DomainEventConfigurationException`. The event sourcing executor refuses it **before** it stores anything | The same | 500 |
| An event was never dispatched | – | `UndispatchedDomainEventsException`, nothing stored | 500 |
| Cancelled | `OperationCanceledException` as `Left`. Checked before each event; handlers and the publisher get the token | The same, rolled back | As today |
| A domain event arrives at `/dispatch` | – | Error of the envelope mapper, no handler runs | 500, as for an unknown type today |

- **After any `Left` the transaction can no longer commit**, also when the caller goes on.
- `DispatchAsync` belongs to one scope and is not for parallel calls, like the `DbContext` it works with.
- **Attributes on the domain event itself have no effect.** `[RequirePermission]`, `[Transactional]` and `[PrivateMessage]` are read from messages, and a domain event is none. The permission belongs to the command.

## Consumer usage examples

The sketches follow the Booking System. The compiled versions live there and in `examples/Concepts/NEvo.Examples.Concepts`.

The examples are written with the [principles for readable code](code-readability.md#the-principles) in mind: a business decision should be visible at first sight.

### Domain project: only NEvo.Ddd

```csharp
public readonly record struct ReservationId(Guid Value) : ITypedId<ReservationId, Guid>
{
    public static ReservationId From(Guid value) => new(value);
    public override string ToString() => Value.ToString();                  // also for "text" + id
}

public readonly record struct HotelId(Guid Value) : ITypedId<HotelId, Guid>
{
    public static HotelId From(Guid value) => new(value);
    public static explicit operator Guid(HotelId id) => id.Value;           // only where the id is the scope of a permission
    public override string ToString() => Value.ToString();
}

public sealed record HoldGivenUp(ReservationId Reservation, HoldId Hold) : IDomainEvent;
public sealed record Cancelled(ReservationId Reservation) : IDomainEvent;

public sealed class Reservation : AggregateRoot<ReservationId>
{
    public Either<Refusal, Unit> WithdrawProposal()
    {
        if (Status == ReservationStatus.Cancelled)
        {
            return Refusals.ReservationCancelled;
        }

        if (Proposal is { } proposal)
        {
            Raise(new HoldGivenUp(Id, proposal.HoldId));                    // was: the return value
            Proposal = null;
            Version++;
        }

        return unit;
    }
}
```

```csharp
[Fact]
public void WithdrawProposal_WithAProposal_GivesUpItsHold()
{
    // Arrange
    var reservation = AReservation().WithProposal(hold: ProposedHold);

    // Act
    var result = reservation.WithdrawProposal();

    // Assert
    result.Should().BeRight();
    reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, ProposedHold));
}
```

### Module: handler, integration events, registration

```csharp
public sealed class WithdrawPeriodChangeHandler(IAuthorizer authorizer, ReservationsDbContext db, IDomainEventDispatcher domainEvents)
    : ICommandHandler<WithdrawPeriodChange>
{
    public Task<Either<Exception, Unit>> HandleAsync(WithdrawPeriodChange command, IMessageContext context, CancellationToken ct) =>
        authorizer.LoadForChangeAsync(db, new ReservationId(command.ReservationId), ct)
            .BindAsync(reservation => reservation.WithdrawProposal()
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(_ => db.SaveReservationAsync(ct))
                .BindAsync(_ => domainEvents.DispatchAsync(reservation, ct)));
}

// ReservationIntegrationEvents.cs: what leaves the domain, next to the code of the domain
internal static class ReservationIntegrationEvents
{
    public static IServiceCollection AddReservationIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Reservation, HoldGivenUp, PeriodGivenUp>(e => new(e.Reservation.Value, e.Hold.Value))
        .AddIntegrationEventMapping<Reservation, Cancelled, ReservationCancelled>(e => new(e.Reservation.Value));
}

// AddReservations(): the host registers the whole module with this one call
services.AddDomainEvents();
services.AddDomainEventCheck<ReservationsDbContext>();
services.AddReservationIntegrationEvents();
```

### Typed ids in EF Core and permissions

```csharp
protected override void ConfigureConventions(ModelConfigurationBuilder builder) =>
    builder.ConvertTypedIds(typeof(Reservation).Assembly);

// The permission system keeps ScopeDimension<Guid>. The cast works in queries; r.HotelId.Value fails there at run time.
bindings.For<Reservation>().Dimension(HotelScope.Hotel, r => (Guid)r.HotelId);
```

### One handler for several domain events

```csharp
internal sealed class MaintenanceAuditTrail(IAuditLog audit) :
    IDomainEventHandler<MaintenancePlanned>, IDomainEventHandler<MaintenanceChanged>,
    IDomainEventHandler<MaintenanceCompleted>, IDomainEventHandler<MaintenanceCancelled>
{
    public Task<Either<Exception, Unit>> HandleAsync(MaintenancePlanned e, IMessageContext context, CancellationToken ct) =>
        Record("maintenance.planned", e.Maintenance);
    // ...
    private Task<Either<Exception, Unit>> Record(string name, MaintenanceId id)
    {
        audit.Record(new AuditEvent(name, Target: $"maintenance:{id}"));
        return UnitExt.DefaultEitherTask;
    }
}
```

### Event sourcing

```csharp
public abstract record DocumentDomainEvent(Guid DocumentId) : IAggregateEvent<Document, Guid>   // was: Event, IAggregateEvent<...>
{
    public Guid StreamId => DocumentId;
}

// Only when other modules or services have to know:
public sealed record DocumentWasApproved(Guid DocumentId) : Event;

internal static class DocumentIntegrationEvents
{
    // Others may rely on an approved document only, so a draft and its changes are not announced.
    public static IServiceCollection AddDocumentIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Document, DocumentApproved, DocumentWasApproved>(e => new(e.DocumentId));
}

services.AddEventSourcing(typeof(Document));                          // no transaction and no check needed
services.AddDocumentIntegrationEvents();
```

### Several integration events from one domain event

Two calls, each independent of the other: they can stand in two slices. The second needs the lines of the order, which the event does not carry, so it asks for the aggregate.

```csharp
/// <summary>Public contract DTO for an order line (separate from the domain OrderLine type).</summary>
public sealed record OrderLineDto(Guid ProductId, int Quantity);

/// <summary>For everyone: the order is off.</summary>
public sealed record OrderWasCancelled(Guid OrderId) : Event;

/// <summary>For the warehouse: these goods can go back on the shelf.</summary>
public sealed record GoodsReleased(Guid OrderId, IReadOnlyList<OrderLineDto> Lines) : Event;

internal static class CancelOrder
{
    // Two independent mappings of one event. The second needs the lines, which the event does not carry.
    public static IServiceCollection AddCancelOrder(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Order, OrderCancelled, OrderWasCancelled>(e => new(e.Order))
        .AddIntegrationEventMapping<Order, OrderCancelled, GoodsReleased>(
            (order, e) => new(e.Order, [.. order.Lines.Select(line => new OrderLineDto(line.Product, line.Quantity))]));
}
```

### A mapper: when one event at a time is not enough

An aggregate can have several, each for one purpose, and mappings next to them. The complete example, with slices that add to one aggregate, is in
[Readable code](code-readability.md#2-announcing-events-when-one-line-is-not-enough).

```csharp
/// <summary>A header with its lines: the warehouse can pack only a complete order, so it gets one event and not one per line.</summary>
internal sealed class OrderWithLinesMapper : IIntegrationEventMapper<Order>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
    {
        var lines = raised.OfType<LineAdded>().Select(line => new OrderLineDto(line.Product, line.Quantity)).ToList();
        foreach (var placed in raised.OfType<OrderPlaced>())
        {
            yield return new OrderWasPlaced(placed.Order, placed.Customer, lines);
        }
    }
}

services.AddIntegrationEventMapper<Order, OrderWithLinesMapper>();
```

### Base and derived aggregates

A sketch with invented names; the behaviour is tested in the framework.

```csharp
services.AddIntegrationEventMapping<Payment, PaymentSettled, PaymentWasSettled>(e => new(e.Payment));          // every payment
services.AddIntegrationEventMapping<CardPayment, PaymentSettled, CardFeeIsDue>((card, e) => new(e.Payment, card.Fee));   // only cards
```

A settled `CardPayment` announces `PaymentWasSettled` and then `CardFeeIsDue`, whichever line was registered first. Another kind of payment announces only the first. When a kind of payment must **not** announce it, the mapping
is registered for the kinds that do, and not for `Payment`.

### A check for another store

Only for aggregates that are kept outside EF Core. It does not replace `AddDomainEventCheck` for a `DbContext` in the same host. `RoomFiles` is a repository of the application, scoped, that remembers what it saved.

```csharp
internal sealed class RoomFilesCheck(RoomFiles files) : ITransactionValidator
{
    public Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken)
    {
        var forgotten = files.Saved.Where(aggregate => aggregate.DomainEvents.Count > 0).Select(aggregate => aggregate.GetType().Name).ToList();
        return Task.FromResult<Either<Exception, Unit>>(forgotten.Count == 0
            ? Unit.Default
            : new UndispatchedDomainEventsException($"Domain events were never dispatched: {string.Join(", ", forgotten)}."));
    }

    // The changes are rolled back, so their events never happened.
    public void Abandon(ITransactionBoundary transaction)
    {
        files.Saved.ForEach(aggregate => aggregate.TakeDomainEvents());
        files.Saved.Clear();
    }
}

services.AddScoped<RoomFiles>();
services.AddCustomDomainEventCheck<RoomFilesCheck>();
```

### Why each type exists (AC11)

| Type | Replaces hand-written code in at least two places, or prevents a mistake |
|---|---|
| `IDomainEvent` | **Prevents** sending a private event: it is no message, so `IEventPublisher` does not accept it |
| `IEntity<TId>`, `IAggregateRoot<TId>` | **Replace** `IProjectable<TId>` and the old `IAggregateRoot<TId>`; no additional types. Now usable without Messaging |
| `IDomainEventSource`, `AggregateRoot<TId>` | **Replace** the list, its reading and its emptying in `Reservation` and `Room` |
| `ITypedId<,>`, `ConvertTypedIds` | **Replace** one converter per id and context (`HoldId` alone is mapped in three places). **Prevent** swapped ids: `Room.Hold` takes three `Guid` in a row |
| `Refusal`, `ToException` | **Replace** the same type and translation in Availability and Reservations |
| `IDomainEventHandler<T>` | **Replaces** the audit entry in four maintenance handlers |
| `AddIntegrationEventMapping` (a method, no type) | **Replaces** the mapper class in Booking and in Documents, and the decision which event to publish, spread over four reservation handlers. **Prevents** a private event from becoming public by accident |
| `IIntegrationEventMapper<T>` | **Replaces** nothing in Booking. **Prevents** many small messages where receivers need one: a header with its lines, a summary, the last value |
| `IAggregateIntegrationEventMapper<T>` | **Prevents** duplicating aggregate state into every domain event when a batch mapper needs post-handler state alongside all events of the dispatch (D39) |
| `IDomainEventDispatcher` | **Prevents** a failed handler from being ignored, and events from being published twice |
| `DomainEventOptions` | **Prevents** losing events silently, and still allows hosts without EF Core |
| `DomainEventConfigurationException` | **Prevents** the mistakes of the start/registration table across `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework`, and lets tests tell them from a failing handler |
| `UndispatchedDomainEventsException`, `AddDomainEventCheck` | **Prevent** a forgotten dispatch |
| `AddCustomDomainEventCheck` (a method, no type) | **Prevents** that a host without EF Core has to switch the rule off to start |
| `ITransactionValidator` | **Prevents** a commit in a wrong state. Without it, every check needs its own wrapper around `ITransactionProvider`, and their order matters |

## Compatibility & migration notes

**A host without these packages:** no change of behaviour, no new assembly. The copied tests of `NEvo.Transactions` (110), `NEvo.Messaging` (221) and
`NEvo.Messaging.EntityFramework` (267, SQL Server included) pass unchanged on the prototype (*run*).

**Breaking changes**

| Change | Who is affected | What to do | If it is forgotten |
|---|---|---|---|
| `DomainEventAttribute` removed | Events marked `[DomainEvent]`. Nobody in this repository | `[PrivateMessage]` for a message that stays in the host, or a real domain event | Does not compile |
| `IAggregateRoot<TId>` moved from `NEvo.Ddd.EventSourcing` to `NEvo.Ddd` | Every event-sourced aggregate | `using NEvo.Ddd;` | Does not compile |
| `IProjectable<TId>` removed | Nobody in this repository uses it directly | `IEntity<TId>` | Does not compile |
| Aggregate events must **not** derive from `Event` (until now they had to) | Every event of an event-sourced aggregate | Remove `: Event` | The host does not start, or the executor refuses the event before storing it |
| `Id` and `CreatedAt` of aggregate events are gone | Code and tests that read them; owners of an `IEventStreamStore` | A time that matters to the business becomes a property of the event, filled from the command. Technical values belong to the record of the store | Does not compile. **A store that serializes events must keep both values itself if it needs them** |
| Aggregate events are no longer published | `IEventHandler<T>` for them, receivers in other hosts, outbox routes | Inside the bounded context: `IDomainEventHandler<T>`. For others: an integration event and a line with `AddIntegrationEventMapping`, or a mapper | `IEventHandler<T>` does not compile, a route stops the start. **A receiver in another host simply hears nothing**: check them by hand |
| Constructor of `EventSourcedCommandExecutor` takes `IDomainEventDispatcher` | Code and tests that create it by hand | Pass the dispatcher or a test double | Does not compile |

*Run*: the Documents example and all 85 tests of `NEvo.Ddd.EventSourcing.Tests` and `NEvo.EventSourcingExample.Tests` pass on the prototype after exactly these steps.

**Changes against the code already in this branch** (no release has them): several mappers per aggregate instead of one, a derived aggregate also uses the mappers of its base class, and
`UndispatchedDomainEventsException` is in `NEvo.Ddd` instead of `NEvo.Ddd.EntityFramework`.

**Booking.** The JSON of messages and the HTTP API stay (R22). The database schema stays too: a typed id is stored in the same column. The existing tests
for pending model changes have to prove it (*inferred*).
