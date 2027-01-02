---
id: guides.domain-driven-design
type: product
title: Domain-driven design
status: current
summary: >
  When to use domain-driven design with NEvo and when not to: aggregates, domain events, integration events made from them,
  typed ids, the check for forgotten events, and a verdict for each common DDD pattern.
read_when:
  - deciding whether a module needs aggregates and domain events
  - raising, handling or announcing domain events
  - using strongly typed ids
  - choosing how to write a domain service, policy, factory, repository or specification
---

# Domain-driven design

## Goal

Decide which of your modules need a domain model, and build one: an aggregate that raises domain events, handlers that
react to them in the transaction of the command, integration events for other modules, and typed ids. Aggregates that are
[event sourced](event-sourcing.md) use the same events and mappings.

## Prerequisites

- A working command dispatch ([Commands](commands.md)) with transactions
  ([Transactional execution](transactional-execution.md)).
- For the parts you use: [`NEvo.Ddd`](../reference/packages/NEvo.Ddd.md) in domain projects,
  [`NEvo.Messaging.Ddd`](../reference/packages/NEvo.Messaging.Ddd.md) in the module that dispatches, and
  [`NEvo.Ddd.EntityFramework`](../reference/packages/NEvo.Ddd.EntityFramework.md) where EF Core stores the aggregates. See
  [Choosing packages](choosing-packages.md#domain-driven-design).

All of it is optional. A module that does not use it gets no new dependency and no changed behaviour.

## Steps

### 1. Decide whether a module needs it

Use it where a module **decides** something: rules that depend on the current state, a refusal the business can name,
consequences that follow from a change. Leave it out where a module only creates, reads, updates and deletes data:
[Application modules](application-modules.md#plain-data) shows such a module from the table to the screen.

The [booking system](example-app-walkthrough.md) has both:

| Module | What it does | How it is built |
|---|---|---|
| [Reservations](../../examples/BookingSystem/NEvo.Booking.Reservations.Domain/Reservation.cs) | A reservation is pending, confirmed or cancelled, with a proposed period and holds to give up | Aggregate, domain events, mappings, typed ids |
| [Availability](../../examples/BookingSystem/NEvo.Booking.Availability.Domain/Room.cs) | Two claims on a room never overlap; maintenance has its own life | Aggregate, domain events, typed ids |
| [RoomManagement](../../examples/BookingSystem/NEvo.Booking.RoomManagement/UseCases/RegisterRoom.cs) | Keeps hotels and rooms | No DDD package. Its handlers publish integration events with `IEventPublisher` |

A CRUD module can still tell others what happened: an integration event needs no domain event.

### 2. Know the building blocks

| Type or method | What it is for |
|---|---|
| `AggregateRoot<TId>` | Optional base class of a state-based aggregate. `Raise` records a domain event |
| `IDomainEventSource` | The same for an aggregate that cannot derive from the base class |
| `IDomainEvent` | A plain record that says what happened. Private to its bounded context |
| `IEntity<TId>`, `IAggregateRoot<TId>` | Optional contracts for identity |
| `ITypedId<TSelf, TValue>` | A strongly typed id |
| `Refusal`, `RefusalExtensions.ToException` | A business "no" as a value, and its error for a message (409 over HTTP) |
| `IDomainEventHandler<T>` | Reacts to a domain event in the transaction of the command |
| `IDomainEventDispatcher` | Handles the waiting events of an aggregate and announces what others have to know |
| `AddIntegrationEventMapping` | One domain event becomes one integration event |
| `IIntegrationEventMapper<TAggregate>` | A class for everything else: join, sum up, choose |
| `IAggregateIntegrationEventMapper<TAggregate>`, `AddAggregateIntegrationEventMapper` | A mapper class that also gets the aggregate ([example](../../examples/Concepts/NEvo.Examples.Concepts/Ordering/Integration/ChangeOrder.cs)) |
| `AddDomainEventCheck<TDbContext>` | Fails the transaction when an event was never dispatched (EF Core) |
| `AddCustomDomainEventCheck<TValidator>` | The same for another store |
| `ConvertTypedIds` | Stores typed ids as their plain values |

A domain project references only `NEvo.Ddd`, which references nothing.

### 3. Let the aggregate raise events

The aggregate records what happened. It calls nobody
([`Reservation`](../../examples/BookingSystem/NEvo.Booking.Reservations.Domain/Reservation.cs)):

```csharp
public sealed record HoldGivenUp(ReservationId Reservation, HoldId Hold) : IDomainEvent;

public Either<Refusal, Unit> WithdrawProposal()
{
    if (Status == ReservationStatus.Cancelled)
    {
        return Refusals.ReservationCancelled;
    }

    if (Proposal is { } proposal)
    {
        Raise(new HoldGivenUp(Id, proposal.HoldId));
        Proposal = null;
        Version++;
    }

    return unit;
}
```

You can test it without a host: call the method and compare `DomainEvents`.

### 4. Dispatch in the command handler

Change, save, dispatch. Saving first finds an own error or a lost race before anything reaches another module
([`WithdrawPeriodChange.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations/UseCases/WithdrawPeriodChange.cs)):

```csharp
public Task<Either<Exception, SavedReservation>> HandleAsync(
    WithdrawPeriodChange command, IMessageContext context, CancellationToken cancellationToken) =>
    db.FindInHotelAsync(command.HotelId, command.ReservationId, cancellationToken)
        .BindAsync(reservation => db.RequireVersion(reservation, command.Version))
        .BindAsync(current => current.WithdrawProposal().MapLeft(RefusalExtensions.ToException).Map(_ => current))
        .BindAsync(async current =>
        {
            await db.SaveChangesAsync(cancellationToken);
            return await domainEvents.DispatchAsync(current, cancellationToken)
                .MapAsync(_ => new SavedReservation(db.VersionOf(current)));
        });
```

A handler of a domain event is an ordinary class. One class can handle several events
([`MaintenanceAuditTrail`](../../examples/BookingSystem/NEvo.Booking.Availability/UseCases/MaintenanceAuditTrail.cs)). Register it
like every handler, with `MessageHandlerExtractorConfiguration`.

### 5. Register the module and configure the host

A module registers itself with one call of the host
([Reservations](../../examples/BookingSystem/NEvo.Booking.Reservations/ReservationsModule.cs)):

```csharp
services.AddDomainEvents();
services.AddDomainEventCheck<ReservationsDbContext>();
services.AddReservationIntegrationEvents();
```

`DomainEventOptions` applies to the **whole host**, and every call configures the same object. A module calls
`AddDomainEvents()` without parameters. Only the host passes options:

```csharp
services.AddDomainEvents(options => options.RequireTransaction = false);    // in the host only
```

| Option (default `true`) | Meaning |
|---|---|
| `RequireTransaction` | Dispatching without a transaction is an error |
| `RequireUndispatchedEventCheck` | The host does not start without a check for forgotten events |

Switch one off only when you accept that events can then be handled without a transaction, or be lost without a word.

### 6. Announce integration events

A domain event stays inside its bounded context. What others have to know is an integration `Event` in your Contracts, and
you say which domain events become which. Announce every domain event, unless there is a business reason not to, and write
that reason as a comment.

| I need | I use |
|---|---|
| One event becomes one | A mapping |
| One event becomes several, of different types | A mapping for each. They can stand in different slices |
| The integration event needs data that the event does not carry | A mapping that also gets the aggregate |
| Several events become one: a header with its lines, a summary, the last value | A mapper class |
| Several events become one that needs data the events do not carry | A mapper class that also gets the aggregate |
| One event becomes several of the same type; a condition; a service is needed | A mapper class |
| Something only for one kind of aggregate | A mapping or mapper of the derived class. Those of the base class still apply. In event sourcing a derived class is a state: register for the aggregate |
| A fixed order between two integration events of one dispatch | One mapper class that announces both. Otherwise those of mappings come before those of mappers |

#### One event becomes one

One line that reads "from, to"
([`ReservationIntegrationEvents.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations/Integration/ReservationIntegrationEvents.cs)):

```csharp
/// <summary>What other modules hear of a reservation.</summary>
internal static class ReservationIntegrationEvents
{
    public static IServiceCollection AddReservationIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Reservation, HoldGivenUp, PeriodGivenUp>(e => new(e.Reservation.Value, e.Hold.Value))
        .AddIntegrationEventMapping<Reservation, Cancelled, ReservationCancelled>(e => new(e.Reservation.Value));
}
```

#### Leaving an event out

Say why, where the reader looks for the announcement:

- [Maintenance events](../../examples/BookingSystem/NEvo.Booking.Availability.Domain/MaintenanceEvents.cs) are not
  announced: maintenance claims a period in Availability itself, so no other module has anything to do.
- [Documents](../../examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/Integration/DocumentIntegrationEvents.cs)
  announces the approval only: others may rely on an approved document, not on a draft.
- `Reservation.Cancel()` raises only `Cancelled`: "cancelled" already says that every hold is given up.

#### Several integration events from one domain event

Two calls, independent of each other, so they can stand in two slices
([`CancelOrder.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Ordering/Integration/CancelOrder.cs)):

```csharp
// Two independent mappings of one event. The second needs the lines, which the event does not carry.
public static IServiceCollection AddCancelOrder(this IServiceCollection services) => services
    .AddIntegrationEventMapping<Order, OrderCancelled, OrderWasCancelled>(e => new(e.Order))
    .AddIntegrationEventMapping<Order, OrderCancelled, GoodsReleased>(
        (order, e) => new(e.Order, [.. order.Lines.Select(line => new OrderLineDto(line.Product, line.Quantity))]));
```

A contract takes primitive values and types of its own, such as `OrderLineDto`, never a type of the domain
([`OrderingEvents.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Ordering/Contracts/OrderingEvents.cs)).

A mapping that asks for the aggregate sees it **as it is after the handlers** of its domain events, not as it was when the
event was raised. When the value of that moment matters, put it into the domain event. Event sourcing cannot use this form:
it does not compile. If an aggregate that collects events is dispatched by its events only, the dispatch fails.

#### A mapper: join or summarize

A mapper sees all events of one dispatch. It is an ordinary scoped class, so it can use services from its constructor
([`PlaceOrder.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Ordering/Integration/PlaceOrder.cs)):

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
```

#### A mapper that also gets the aggregate

Several products removed in one dispatch are one change for the warehouse, which needs the lines that are left. The events
do not carry them ([`ChangeOrder.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Ordering/Integration/ChangeOrder.cs)):

```csharp
internal sealed class ChangedOrderMapper : IAggregateIntegrationEventMapper<Order>
{
    public IEnumerable<Event> Map(Order order, IReadOnlyList<IDomainEvent> raised)
    {
        // OrderWasChanged tells the warehouse what to pack, and nobody packs a cancelled order.
        if (!order.IsCancelled && raised.OfType<ProductRemoved>().Any())
        {
            yield return new OrderWasChanged(order.Id, [.. order.Lines.Select(line => new OrderLineDto(line.Product, line.Quantity))]);
        }
    }
}
```

It is registered with `AddAggregateIntegrationEventMapper<Order, ChangedOrderMapper>()`. It sees the aggregate after the
handlers, and like a mapping with the aggregate it does not work for event sourcing.

The mapper checks `!order.IsCancelled`: `OrderWasChanged` tells the warehouse what to pack, and nobody packs a cancelled
order. So removing a product and cancelling the order in one dispatch announces `OrderWasCancelled` and `GoodsReleased`,
and no `OrderWasChanged`.
`GoodsReleased` lists the lines that are left after the handlers, so it does not name the removed product. A receiver that
frees the whole order on `OrderWasCancelled` needs no more. When a receiver has to be told about that product, dispatch
the removal first: its `OrderWasChanged` shows the order without it.

#### Registration, inheritance and order

Each slice registers what it announces, any number of mappings and mappers, and the module puts the slices together
([`OrderingModule.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Ordering/OrderingModule.cs)):

```csharp
public static IServiceCollection AddOrdering(this IServiceCollection services) => services
    .AddDomainEvents()
    .AddPlaceOrder()      // PlaceOrder.cs: AddIntegrationEventMapper<Order, OrderWithLinesMapper>()
    .AddCancelOrder()
    .AddChangeOrder()
    .AddMoveStock();
```

- **Registrations add up along inheritance.** What is registered for a base class applies to every derived class. A derived
  class cannot switch one off: when a kind must not announce something, register it for the kinds that do.
- **Event-sourced states are refused at start.** `ApprovedDocument` is a state of `Document`, and events are dispatched for
  `Document`, so a mapping for the state would never run. The error names the aggregate to register for.
- **The same registration twice is refused**, also across a base and a derived class, because it would publish twice. The
  usual cause is a module that is registered twice.
- **Order:** first the mappings, in the order the events were raised (for one event: base class first, then by
  registration), then the mappers of both kinds, base class first, then by registration. So an order that is placed and cancelled in one
  dispatch announces `OrderWasCancelled`, a mapping, before `OrderWasPlaced`, from a mapper. When a receiver depends on the
  order, let one mapper announce both.
- A mapping or mapper that returns `null` fails the dispatch, and nothing is published.

#### The group of a mapper is one dispatch

[`StockSummaryMapper`](../../examples/Concepts/NEvo.Examples.Concepts/Ordering/Integration/MoveStock.cs) turns the `StockMoved` events of
one dispatch into one `StockLevelChanged`:

| How you dispatch twenty moves | What others receive |
|---|---|
| Move twenty times, dispatch once | One `StockLevelChanged` |
| Move and dispatch, twenty times | Twenty `StockLevelChanged` |

Dispatch once, unless something must happen in between. Single-line mappings are not affected.

A summary **across commands**, such as "the last reading of a sensor in every hour", is out of reach of a mapper. Let a
domain event handler collect the readings in a state of its own, and let a job or a command announce the result.

**Test what each module announces.** Dispatch the aggregate with a publisher that records, as
[`OrderingExampleTests`](../../tests/NEvo.Examples.Concepts.Tests/OrderingExampleTests.cs) does. It is the contract
other modules build on.

### 7. Rely on the life of a domain event

- Events are handled in the order they were raised. Each goes to all its handlers before the next starts.
- Events leave the aggregate when a round starts, before the first handler. They are never put back.
- An event that a handler raises on the **same** aggregate joins the running dispatch. Mappings and mappers run once, at the
  end, and see all events of the call.
- A handler that changes **another** aggregate dispatches that one itself, as a group of its own.
- A second dispatch of the same aggregate finds nothing. Events raised since then form a new group.
- Handlers work in the transaction and the `DbContext` of the command. A handler that asks for `RequiresNew` or `Suppress`
  stops the start.
- A domain event never leaves the host: not to the outbox, the inbox or `/dispatch`.

**Dispatching again from inside a dispatch** depends on the phase:

| A dispatch of the same aggregate from | Does |
|---|---|
| A domain event handler | Returns success at once. The running dispatch takes the new events |
| An in-process handler of a published integration event | Starts a new group of its own, in the same transaction |

**The loop guard** allows 32 rounds **within one dispatch call**. A new dispatch started from an integration event handler
counts from zero, so the guard does not catch a cycle that goes through integration events.

**Failures:**

| Situation | Result |
|---|---|
| One of several handlers fails | Later handlers and events do not run; nothing is mapped or published |
| A domain event handler refuses | The refusal arrives as itself, so HTTP answers 409 |
| `IEventPublisher` fails | Its error passes through unchanged. A failing in-process handler stays an `AggregateException`, so a failure of another module does not look like a refusal of this command |
| You ignore the error and return `Right` | Nothing is committed: `TransactionAbortedException` with the cause inside |
| Handlers keep raising events | Error after 32 rounds |
| The call is cancelled | `OperationCanceledException`, rolled back |

After any failed dispatch the transaction can only roll back. The check then discards the events still waiting on the
aggregates it knows, because their changes never happened. Do not use an object of a failed operation again. A **retry** of
the transaction gets a new scope, loads new aggregates and raises their events again, and only the last attempt is stored.

The rollback is local. What another system has already done needs compensation, such as the `ReleaseHold` command of the
booking system; see [Cross-service messaging](cross-service-messaging.md#clean-up-after-a-failed-call).

### 8. Use typed ids

A typed id stops you from passing a `RoomId` where a `HotelId` belongs
([`Ids.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations.Domain/Ids.cs)):

```csharp
public readonly record struct HotelId(Guid Value) : ITypedId<HotelId, Guid>
{
    public static HotelId From(Guid value) => new(value);

    /// <summary>Only where the id is the scope of a permission.</summary>
    public static explicit operator Guid(HotelId id) => id.Value;

    public override string ToString() => Value.ToString();
}
```

```csharp
protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
    configurationBuilder.ConvertTypedIds(typeof(Reservation).Assembly);
```

| Rule | Why |
|---|---|
| Each module defines its own ids, `HotelId` too. Contracts, commands and HTTP keep `Guid`; a handler converts at the border | A module does not share its domain types |
| Override `ToString()` with `Value.ToString()` | Otherwise audit targets and `"hotel " + id` read `HotelId { Value = … }` |
| Bind a permission scope with a cast: `reservation => (Guid)reservation.HotelId` | The cast works in queries, object checks and bulk updates |
| Compare ids in `Where`; never `id.Value` | `Id.Value` inside an EF Core `Where` fails at run time |
| Sort **in memory** by `.Value` | `ITypedId` is not `IComparable`. `OrderBy(x => x.Id)` translates in an EF Core query but throws `InvalidOperationException` on a list, as in [`WaitingPageAsync`](../../examples/BookingSystem/NEvo.Booking.Reservations/UseCases/FindReservations.cs) |

The column is the same as for a `Guid`, so typed ids need no migration.

### 9. Check that no event is forgotten

`AddDomainEventCheck<TDbContext>()` fails a transaction with `UndispatchedDomainEventsException` when an aggregate that a
checked context saved or tracks still has events. Call it for **every** `DbContext` that stores aggregates.

An aggregate of your own `IDomainEventSource`, stored with EF Core, must expose `DomainEvents` **without a setter**, also no
private one, or mark it `[NotMapped]`. Otherwise EF Core refuses the model: `The property 'X.DomainEvents' is of an
interface type`.

#### Aggregates in another store

Write a check of your own, an `ITransactionValidator`, and register it with `AddCustomDomainEventCheck<TValidator>()`.
Here `RoomFiles` is a scoped repository of the application that remembers what it saved:

```csharp
internal sealed class RoomFiles
{
    public List<IDomainEventSource> Saved { get; } = [];
}

internal sealed class RoomFilesCheck(RoomFiles files) : ITransactionValidator
{
    public Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken)
    {
        Either<Exception, Unit> answer = Unit.Default;
        if (files.Saved.Any(aggregate => aggregate.DomainEvents.Count > 0))
        {
            answer = new UndispatchedDomainEventsException("Domain events of a room file were never dispatched.");
        }

        return Task.FromResult(answer);
    }

    // The changes are rolled back, so their events never happened.
    public void Abandon(ITransactionBoundary transaction)
    {
        files.Saved.ForEach(aggregate => aggregate.TakeDomainEvents());
        files.Saved.Clear();
    }
}
```

```csharp
services.AddScoped<RoomFiles>();
services.AddCustomDomainEventCheck<RoomFilesCheck>();
```

- **A custom check does not cover EF Core.** Every `DbContext` that stores aggregates still needs
  `AddDomainEventCheck<TDbContext>()`, also next to a custom check. The host does not start when a `DbContext` in NEvo
  transactions stores such aggregates without it, while `AddDomainEvents()` is used and `RequireUndispatchedEventCheck`
  is on.
- **A validator only validates.** It changes no data, sends nothing and calls no other system.
- **Its rollback is local.** It undoes what this transaction stored, not what another system did. That is compensation.
- It is asked in the scope that opened the transaction. A repository of a nested scope has to share what it noted, for
  example by `TransactionId`.

#### What the EF Core check does not see

- An aggregate that no checked context tracks or has saved, for example one loaded with `AsNoTracking`.
- An aggregate added and removed again before any save: EF Core stops tracking it, and nothing of it is stored.
- Work outside a NEvo transaction, or a transaction opened directly on `IEfTransactionCoordinator`.
- A host in which nothing of this is registered: aggregates work, but nobody dispatches and nobody checks.
- Pooled `DbContext` types, which are not supported.

### 10. Pick patterns

| Pattern | Verdict | Why | In code |
|---|---|---|---|
| Entity | Plain class. `IEntity<TId>` is optional | Identity is a property; nothing in NEvo needs a base class | [`Claim`](../../examples/BookingSystem/NEvo.Booking.Availability.Domain/Claim.cs), [`Maintenance`](../../examples/BookingSystem/NEvo.Booking.Availability.Domain/Maintenance.cs) |
| Aggregate root | Framework: `AggregateRoot<TId>` | It replaces the list of events, its reading and its emptying in every aggregate | [`Room`](../../examples/BookingSystem/NEvo.Booking.Availability.Domain/Room.cs) |
| Value object | Application code: a record | C# records already compare by value. Keep the constructor private and validate in a factory | [`Period`](../../examples/BookingSystem/NEvo.Booking.Availability.Domain/Period.cs), [`Money`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/Domain/Money.cs) |
| Strongly typed id | Framework: `ITypedId`, `ConvertTypedIds` | It stops swapped ids and needs one converter for all of them | [`Ids.cs`](../../examples/BookingSystem/NEvo.Booking.Availability.Domain/Ids.cs) |
| Domain event | Framework: `IDomainEvent`, dispatcher, check | Order, failures and forgotten events are the same work everywhere | [`ReservationEvents.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations.Domain/ReservationEvents.cs) |
| Integration event | Framework: `Event`, mappings, mappers | It keeps private events private and uses the delivery NEvo has | [`PeriodGivenUp`](../../examples/BookingSystem/NEvo.Booking.Reservations.Contracts/PeriodGivenUp.cs) |
| Domain service | Application code: a plain class | For a rule of two aggregates that belongs to neither | [`MoneyTransfer`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/Domain/Services/MoneyTransfer.cs) |
| Domain policy | Application code: an interface of your own | For a rule that varies; the host picks one | [`TransferFeePolicy`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/Domain/Policies/TransferFeePolicy.cs) |
| Factory | Application code: a static method | A class is worth it only when making the object needs services or other data | [`Wallet.Open`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/Domain/Wallet.cs), [`Reservation.Reserve`](../../examples/BookingSystem/NEvo.Booking.Reservations.Domain/Reservation.cs) |
| Repository | Application code: extension methods on the `DbContext`. A generic repository is not recommended | The `DbContext` already is one. Load with the claimed scope so no caller forgets it | [`WalletQueries.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/Persistence/WalletQueries.cs), [`ReservationLookup.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations/Persistence/ReservationLookup.cs) |
| Specification | Application code: a named expression. A base class is not recommended | An expression translates to SQL as it is | [`WalletSpecifications`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/Persistence/WalletSpecifications.cs) |

#### Where a domain service and a policy stand

In a module under `examples` both are part of the domain, in `Domain/Services` and `Domain/Policies`, and only when the
module has one ([layout of a module](../development/coding-conventions.md#layout-of-a-module)). A rule of one aggregate
stays on the aggregate.

[`MoneyTransfer`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/Domain/Services/MoneyTransfer.cs) is the model: it gets two
loaded wallets, checks the rule that concerns both, changes them, and asks
[`ITransferFeePolicy`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/Domain/Policies/TransferFeePolicy.cs) for the fee. The
handler of [`TransferMoney`](../../examples/Concepts/NEvo.Examples.Concepts/Wallets/UseCases/TransferMoney.cs) loads the wallets
and calls it.

A domain service loads nothing, saves nothing and calls nobody, and it knows no permission, clock or setting.
[`RoomHolds`](../../examples/BookingSystem/NEvo.Booking.Reservations/UseCases/RoomHolds.cs) is the counterexample: it looks like a
domain service, but it asks Availability and releases a hold after a failure. That is application code, beside the use
cases.

It stays inside one module: changing several aggregates means one transaction over all of them. Between modules use an
integration event or a command.

## Constraints and failure modes

- Domain events are handled synchronously in the transaction of the command. Slow or remote work belongs behind an
  integration event and the [outbox](inbox-outbox.md).
- In a monolith the handler of an integration event runs in the same transaction, so its failure rolls back everything.
  Between services it runs later, after the publisher committed.
- Events of an event-sourced aggregate are stored before they are dispatched. A failed handler does not remove them from a
  store outside the transaction.
- An `[Audited]` domain event handler needs an operation name, such as `[Audited("room.moved")]`
  ([known issue](../project/known-issues.md#an-audited-domain-event-handler-is-recorded-under-an-internal-name)).
- Start-up and dispatch errors are listed in [Troubleshooting](troubleshooting.md#domain-events).

## Verification

`dotnet test tests/NEvo.Examples.Concepts.Tests` runs the shop and wallet examples, and
`dotnet test tests/NEvo.Booking.Tests` the booking system. In your application, a test that dispatches an aggregate and
checks the published events confirms the mappings.

## Next steps

[Events](events.md), [Event Sourcing](event-sourcing.md), the
[booking system walkthrough](example-app-walkthrough.md) and the package references of
[`NEvo.Messaging.Ddd`](../reference/packages/NEvo.Messaging.Ddd.md) and
[`NEvo.Ddd.EntityFramework`](../reference/packages/NEvo.Ddd.EntityFramework.md).
