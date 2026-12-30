# Solution options

**Question of this document:** when does a domain event leave the aggregate, and who decides that moment (Q3)? The other open questions of the
[overview](overview.md#open-questions) are answered in [Decisions that hold for every model](#decisions-that-hold-for-every-model).

**Answer:** Model C. The aggregate collects its events, the command handler says when they go out, and the transaction refuses to commit while an event
is left. The owner chose it in the review of 2026-12-30 and confirmed it at the architecture gate. This document keeps the comparison; what is binding now is in the
[decisions](decisions.md), the [architecture](architecture.md) and the [API draft](api-draft.md).

- **The moment of dispatch is a business rule in Booking.** `ChangeReservationPeriod` needs the events *after* its call to Availability,
  `ConfirmReservation` needs them *before*. One automatic moment cannot serve both.
- **A domain event is a plain C# type, private to its bounded context.** NEvo's existing event pipeline handles it, inside the command's transaction.
- **An integration event is made by a mapper** that sees all events of one dispatch, so several can become one. Event sourcing uses the same mapper.
- **A failure cannot be ignored.** When a domain event handler fails, nothing is committed, even if the caller drops the error.

In this document, *run* means observed in a temporary program (SQLite unless SQL Server is named); *read* means seen in the source or documentation;
*inferred* means a conclusion that nothing has tested yet. F, R, AC and Q numbers are those of the overview.

## Existing solutions & framework constraints

| Need | Already there | Missing |
|---|---|---|
| Value objects | C# `record` with a private constructor and `Create`, as `Period` does | Nothing |
| Run handlers in the command's transaction, in order | `IEventPublisher` with `SequentialEventProcessingStrategy` | It accepts only types that derive from `Event`. Without a transaction, the other handlers still run after a failed one (*read*) |
| A new kind of handler | `IMessageHandlerFactory`, the documented extension point. Event sourcing uses it | Nothing. A plain domain event was handled through it (*run*) |
| Keep an event inside the host | `[PrivateMessage]`, `[DomainEvent]` | `/dispatch` ignores both: a private event sent there returned 200 and its handler ran (*run*, confirms F3). The inbox stores it too |
| Reliable delivery, order, repeated messages | Outbox delivery, `[PartitionKey]`, inbox | Nothing |
| Collect events in an aggregate, map them to integration events, notice a forgotten one | Nothing | **This is the new part** |
| Refuse a commit | `ITransactionProvider` can be wrapped from outside. Lifecycle observers run too late and cannot change a result | A named place for it, see [The check before the commit](#the-check-before-the-commit) |

**.NET and EF Core** have no domain events. EF Core has what typed ids need: value converters and `ConfigureConventions`.

**NuGet.** Nothing already referenced solves this, and a new package is a non-goal.

| Package | Why not |
|---|---|
| MediatR, MassTransit | A second handler pipeline next to NEvo's. New major versions are commercial ([MediatR](https://github.com/LuckyPennySoftware/MediatR/discussions/1123), [MassTransit](https://masstransit.io/introduction/v9-announcement)) |
| Wolverine | Also a pipeline of its own. It [collects domain events from the EF change tracker](https://wolverine.netlify.app/guide/durability/efcore/domain-events), the idea of models A and B |
| Vogen, StronglyTypedId | Source generators for typed ids. A `record struct` is one line in C#; see [Q5](#typed-ids-q5) |

**Fixed by the repository:**

- Messages that join a transaction run in the **same DI scope and the same `DbContext`** as their caller (*read*: `TransactionEngine`). In the
  monolith, code that looks for "all changed aggregates" inside a nested command also finds those of the outer command.
- `Message` sets a new `Id` and the current time in its constructor. Two equal events that derive from `Event` are therefore **not equal** (*run*).
- Handlers in Booking save before they call another module, so that an own error or a lost race is found first.

## Candidate models

All use the same event type, pipeline, mapper and packages. They differ in **where the events wait and who sends them out**.

| Model | Events wait in | They go out | Known from |
|---|---|---|---|
| **A: on save** | The aggregate | In an EF interceptor, with every `SaveChanges` | Many .NET templates; [eShop](https://learn.microsoft.com/en-us/dotnet/architecture/microservices/microservice-ddd-cqrs-patterns/domain-events-design-implementation) dispatches in its save method too |
| **B: at the end of the handler** | The aggregate | In a NEvo middleware, after the handler succeeded | Unit-of-work middleware |
| **B+C: automatic, with exceptions** | The aggregate | Where a handler calls the dispatcher; whatever is left, at the end of the handler | The strongest alternative to C |
| **C: the handler decides** (chosen) | The aggregate | Where the handler calls the dispatcher. A check before the commit finds forgotten ones | NEvo's explicit `SaveChanges` and `PublishAsync` |
| **D: events as results** | Nowhere. The aggregate method returns them | Where the handler passes them to the dispatcher | `NEvo.Ddd.EventSourcing` today |

### The two handlers that decide

| Step order that must stay | Reason | A | B | B+C | C | D |
|---|---|---|---|---|---|---|
| **Change period:** save, `HoldRoom`, *then* give up the earlier proposal | Otherwise the monolith accepts a period that shares a day with the earlier proposal, and the services refuse it (run in the [earlier Specification](../../archive/update-example-app-to-real-business-case/architecture.md), tested by `AnotherChange_GivesUpTheEarlierProposal_UnlessTheyShareADay`) | **Broken** | Kept | Kept | Kept | Kept |
| The same handler, when storing the event fails | `HoldAsync` releases the new hold today | – | **Lost**: the handler is already over, so the hold stays until its time ends | Kept with an explicit call | Kept | Kept |
| **Confirm:** save, give up the old period, *then* `ConfirmClaim` | A failing outbox is found before Availability makes the claim firm | Kept | **Broken** | Kept with an explicit call | Kept | Kept |
| Somebody forgets the explicit call in one of them | | – | – | **Wrong moment, no error** | Error, nothing stored | Event lost, no error |

A small program with one outer command, two nested commands and one domain event showed the order in one host (*run*):

| Model | Order |
|---|---|
| A | **event**, nested 1, nested 2 |
| B, looking at all changed aggregates | nested 1, **event**, nested 2 – sent by the *nested* handler, in the middle of the outer one |
| B, with a separate list per handler | nested 1, nested 2, **event** |
| C | Where the handler puts it |

### Model C in detail

Usage sketch, **not binding**. Names and signatures are decided in the API draft.

```csharp
// Domain project: no Messaging, no EF Core
public sealed record HoldGivenUp(ReservationId Reservation, HoldId Hold) : IDomainEvent;

public Either<Refusal, Unit> ProposePeriod(Period period, HoldId hold, ...)
{
    ...
    if (Proposal is { } earlier) Raise(new HoldGivenUp(Id, earlier.HoldId));   // was: the return value
    Proposal = new ProposedPeriod(period, hold, ...);
}

// Change period: the new hold first, then what is given up
.BindAsync(_ => db.SaveReservationAsync(ct))
.BindAsync(_ => commands.HoldAsync(newHold, then: () => domainEvents.DispatchAsync(reservation, ct), ct))

// Confirm: what is given up first, then the other module
.BindAsync(_ => db.SaveReservationAsync(ct))
.BindAsync(_ => domainEvents.DispatchAsync(reservation, ct))
.BindAsync(_ => ConfirmClaimAsync(new ConfirmClaim(reservation.HoldId.Value), ct))
```

```mermaid
sequenceDiagram
    participant H as Command handler
    participant D as Dispatcher
    participant I as Domain event handlers
    participant M as Mapper
    participant P as IEventPublisher
    participant T as Transaction
    H->>H: change the aggregate, save
    H->>D: dispatch its events
    D->>D: take the events off the aggregate
    loop until no new event is left
        D->>I: each event, in the order it was raised
    end
    D->>M: all events of this call
    M-->>D: none, one or several integration events
    D->>P: publish them (outbox, or in-process in the monolith)
    H-->>T: success
    T->>T: an event left? then error and rollback
```

### Life of a domain event

This is the contract that the framework promises and tests. A prototype on a copy of the framework ran each case marked *run*.

| Situation | Rule | State |
|---|---|---|
| Order | Events are handled in the order they were raised, one after the other. Each event goes to all its handlers before the next event starts | *run* |
| When an event leaves the aggregate | When the dispatch starts, before the first handler. It is never put back, not even after a failure | *run* |
| **The third of five handlers fails** | The fourth and fifth do not run, and neither do later events, the mapper or the publishing. The dispatch returns the error | *run*. In a transaction NEvo already behaves this way for ordinary handlers (*read*). The dispatcher also marks the transaction as failed, for errors of the mapper and of the publishing |
| **The caller ignores that error** | Nothing is committed anyway. The command ends with `TransactionAbortedException` | *run*, also for an error in the mapper |
| A domain event handler asks for its own transaction (`[Transactional(RequiresNew)]` or `Suppress`) | Refused at start, because its work could stay after a rollback. Today NEvo even lets the outer transaction commit when such a handler fails | The gap and the refusal are *run*. It covers the attribute and `ForHandler` |
| **A handler raises a new event on the same aggregate** | It joins the running dispatch, after the events that were already waiting. The mapper runs once, at the end, and sees all of them. If the handler dispatches the aggregate itself, that call joins the running one too | *run* |
| Events that cause events without end | Error after a fixed number of rounds | *run* |
| A handler changes **another** aggregate | It dispatches the events of that one itself, as a group of its own. If it forgets, the check reports it | *run* |
| **The same aggregate is dispatched twice** | The second call finds nothing and does nothing. Nothing is published twice | *run* |
| **Retry of the transaction** | Every attempt gets a new DI scope, loads new aggregates and raises its events again. Only the last attempt is stored. Objects of a failed attempt must not be used again | *run*, also on SQL Server |
| **The transaction is rolled back** | Events that still wait are discarded: their change was rolled back too. A later operation in the same scope neither reports nor publishes them | *run* |
| Dispatch without an active NEvo transaction | An error for aggregates that collect their events, unless the host has switched this off on purpose, because "all or nothing" cannot be kept. Event sourcing has no such rule | *run* for event sourcing |

### The check before the commit

**Where it lives.** The owner asked for a general, optional extension of transactions, without DDD rules in the coordinator.

| Place | For | Against |
|---|---|---|
| In `EfTransactionCoordinator` | Closest to the commit | DDD rule in general EF code. Works for no other provider |
| Wrap `ITransactionProvider` from outside | No change in NEvo. Worked for commands and `ITransactionalExecutor` (*run* by the reviewer) | Depends on the order of registration. Each further check needs another wrapper that forwards every method |
| **A list of validators that the transaction engine asks before the commit** (recommended) | Order of registration does not matter, several checks can coexist, works for every provider. Knows neither DDD nor EF Core. Useful for other rules too | A small public interface and a change in `NEvo.Transactions`, which need the owner's approval |

If the list is empty, the engine does exactly what it does today. If not, it saves the open changes first, so that the validators see the final state,
and an error of a validator becomes the result of the operation. If the owner does not want a change in the engine, the wrapper is the way back.

**What the prototype showed:**

| Case | Result |
|---|---|
| Forgotten event: command, `ITransactionalExecutor` with a closure, `ITransactionalExecutor` with a service | Error, nothing stored in all three |
| The aggregate is new, only loaded, **deleted**, or raises its event after the last save | Reported in all four |
| **Several `DbContext` types** on one connection, event forgotten in the second one | Reported (also SQL Server) |
| **Nested command** forgets | Reported, everything is rolled back |
| Nested command runs while an event of the outer one still waits | No false alarm. The check runs only where the transaction was opened |
| **`RequiresNew`** runs while an event of the outer transaction still waits | No false alarm, both commit (SQL Server) |
| `RequiresNew` forgets, the outer handler ignores the error | Only the inner transaction is rolled back (SQL Server), which is what `RequiresNew` means |
| Forgotten event in an operation that may be retried | One attempt, then the error. It is not treated as temporary |
| **Host without validators** | Unchanged: the same program commits |

**What it guarantees, and what not.** It finds events of aggregates that a `DbContext` in a NEvo transaction **loaded with tracking or saved**. A deleted aggregate
disappears from the change tracker while its events are still on the object (*run*), so the check notes aggregates when they are saved. It cannot see:

- an aggregate that was never attached to a context (*run*: no error) or was loaded without tracking,
- work outside a NEvo transaction, or a transaction opened directly on the EF coordinator,
- event sourcing. It does not need the check, because the executor receives the events as a result.

**Without the check package** a forgotten event would be lost silently, the very reason to reject Model D. So a host that dispatches events of state-based aggregates
without the check **does not start**, unless it says on purpose that it accepts this (for example because it stores aggregates without EF Core). `AddDomainEvents()` switches this
rule on; a host with event sourcing only is never asked for the check.

### Why not the others

- **A: on save.** Breaks the change of a period. An interceptor cannot return `Either`, so it has to throw. NEvo also saves by itself before each nested
  message, so events would go out at a moment nobody wrote down.
- **B: at the end.** Nothing to call and nothing to forget, but it breaks both handlers that call another module. It also needs a separate list of events
  per handler, because nested commands share the context.
- **B+C.** Six of the eight handlers in Booking would need no line. The price is paid in the other two, where the order matters: a forgotten call sends the events at the wrong
  moment and nobody notices. C reports the same mistake. It also needs the separate lists of B. It can still be added later on the same types.
- **D: events as results.** The cleanest domain: no base class, no hidden list, the same style as event sourcing. But C# does not complain about an unused
  result, so a forgotten event is lost silently. That fails R17 and AC7.

## Decisions that hold for every model

### Packages (Q1)

Approved by the owner in the review.

| Package | Contains | References | Used by |
|---|---|---|---|
| **`NEvo.Ddd`** (new) | Domain event, entity, aggregate root, typed id, refusal | Nothing | Domain projects, event sourcing |
| **`NEvo.Messaging.Ddd`** (new) | Dispatcher, domain event handlers, mapper, translation of refusals | `NEvo.Ddd`, `NEvo.Messaging` | Modules with DDD, event sourcing |
| **`NEvo.Ddd.EntityFramework`** (new) | Check before the commit, conversion of typed ids | `NEvo.Ddd`, `NEvo.EntityFramework` | Hosts and modules with EF Core |
| `NEvo.Ddd.EventSourcing` | As today | Now also `NEvo.Ddd` and `NEvo.Messaging.Ddd` | – |

The names follow the rule in [package boundaries](../../../docs/development/package-boundaries.md#naming-rule). One package for everything would bring
Messaging and EF Core into every domain project (against R18). `IAggregateRepository` stays in event sourcing: it loads streams and versions, which only that style has.

**One aggregate root, two styles.** `IAggregateRoot<TId>` moves to `NEvo.Ddd` and says only that the type has an identity. Its base `IProjectable<TId>`, which nothing else uses,
is replaced by `IEntity<TId>`. **Collecting events is separate:** a small base class for state-based roots, and an interface for those who have a base class of their own.
An event-sourced root uses neither, so it gets no list that stays empty.

### What a domain event is (Q2)

| Option | For | Against |
|---|---|---|
| **Plain type, carried through the pipeline in an internal envelope** (approved) | Domain without Messaging. Events compare by value, so a test can say `Should().Equal(new HoldGivenUp(...))`. Existing registration, telemetry and transaction rules | `NEvo.Messaging` has to know one new internal concept, see below |
| Plain type with a dispatcher of its own | No change in `NEvo.Messaging`. An event can never reach `/dispatch` or the inbox, because it is no message | A second mechanism next to `IEventPublisher` (against R5), without telemetry and middleware |
| Derives from `Event` | Nothing new to build | Messaging in the domain (against R18). Events never compare equal (*run*) |
| Move `Event` to a new small package | Keeps one event type | Every domain event still has a message id and a clock. Moves types that every NEvo application uses |

**The real cost of the envelope: an "in-process message" in `NEvo.Messaging`.** The inbox and `/dispatch` cannot see `NEvo.Messaging.Ddd`, so the concept has to live below them.
It is **internal**, shared through `InternalsVisibleTo` as other NEvo packages already do. The envelope therefore never becomes a public contract, and applications cannot
build on it. Five rules follow, each with a test:

1. **Never leaves the host.** No outbox row and no other transport, whatever the host has configured.
2. **Not accepted by `/dispatch`.** See the next table.
3. **No inbox row.** With the setup of the Booking services, one private event writes two inbox rows today (*run*). An event inside one transaction cannot arrive twice.
4. **Always sequential, and a single error stays itself.** A host may set parallel as its default, and parallel handlers run outside the transaction. A refusal from an event handler
   arrives as an `AggregateException` today (*run*), which HTTP answers with 500 and not 409 (*read*).
5. **Always in the transaction of the caller**, whatever the host has set as `DefaultSequentialEventPropagation` (*run*).

**What exactly does `/dispatch` refuse?**

| Rule | Refuses | Effect on hosts without DDD |
|---|---|---|
| **Narrow** (recommended) | Only the envelope of a domain event. The plain type itself is no message, so it is not handled today either (*run*: 500, no handler ran) | **None** (R1). Commands stay as they are, marked or not |
| Wide | Every event and command explicitly marked `[PrivateMessage]` | A marked type that `/dispatch` accepts today would be refused. Reasonable, but a separate change for everybody |
| By the visibility rule for commands | Every command without an attribute | **Breaks the Booking services**: `HoldRoom`, `ConfirmClaim` and `ReleaseHold` are unmarked and arrive this way (*read*) |

That `/dispatch` accepts a `[PrivateMessage]` type at all is a gap of its own. It is recorded as a separate note for the owner and is not part of this work.

The unused `[DomainEvent]` attribute is removed, so that the name has one meaning. `[PrivateMessage]` stays for applications without DDD.

### Private to the bounded context

The boundary is the **bounded context**, not the process. In Booking that is one module. In the monolith all modules share a process, and still no module may react to a domain event of another.

| Kept by | How |
|---|---|
| Project references | Domain events live in the domain project. A module references its own domain and only the *contracts* of others. `ModuleReferenceTests` already fails otherwise (*read*) |
| Framework | Internal envelope, no transport, no `/dispatch` |
| Example | A test that no contracts project contains or mentions a domain event |
| Guide | The rule, and the integration event as the only way out |

There is no check at run time that compares modules. NEvo does not know what a module is, and the project references already do the job.

### From domain events to integration events (Q4)

**The group is one dispatch call.** One mapper per aggregate sees all events of the call and returns none, one or several integration events. An event it does not
mention stays private.

```csharp
// Not binding. Cancelling gives up up to two holds; other modules hear one event, as today.
public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
{
    var published = new List<Event>();
    foreach (var domainEvent in raised)
    {
        switch (domainEvent)
        {
            case HoldGivenUp givenUp:
                published.Add(new PeriodGivenUp(givenUp.Reservation.Value, givenUp.Hold.Value));
                break;

            case Cancelled cancelled:
                // Says everything: whoever hears it gives up all periods of the reservation.
                return [new ReservationCancelled(cancelled.Reservation.Value)];
        }
    }

    return published;
}
```

**Splitting the call changes the result.** With this mapper and the events `HoldGivenUp` and `Cancelled`:

| Handler | The mapper sees | Other modules hear |
|---|---|---|
| Dispatches once at the end | `[HoldGivenUp, Cancelled]` | `ReservationCancelled` |
| Dispatches after each step | `[HoldGivenUp]`, then `[Cancelled]` | `PeriodGivenUp` and `ReservationCancelled` |

Both are valid programs. The guide gets this example and a rule of thumb: dispatch once, unless something must happen in between. The prototype confirmed that two calls give two groups (*run*).

| Option | Verdict |
|---|---|
| **A mapper that sees the group** | Approved: the only one that joins several events. Plain code, tested without a host |
| Declared pairs (`Map<X>().To(...)`) | Shorter for one to one, but cannot join. Not added |
| A domain event handler that publishes | Always possible, needs nothing new. For the rare case that needs a database query |
| Group per command | Needs the list per handler of model B, and crosses modules in the monolith |

### Event sourcing

The executor publishes every event directly today (F4). It will call the same dispatcher after the append, and the group is the events of one decision. Nothing is public without a mapper;
the owner accepted this as a breaking change. Two ways lead there:

| | **Plain aggregate events** (recommended) | They keep deriving from `Event`, only the publishing changes |
|---|---|---|
| Same kind of event as in state-based aggregates (R10) | Yes | No: one style compares by value, the other does not |
| Old event class after the upgrade | **Does not start:** a new check at start looks at the decision and `Apply` methods of every registered aggregate, also for handwritten handlers, and names the fix (*run*). The executor and the dispatcher refuse the rest. Discovery checks the opposite today (`RequireEventDerivedType`), and only at the first command | Compiles and starts |
| Old `IEventHandler<DocumentApproved>` | **Does not compile** once the event is plain, because the interface accepts only `Event` | Compiles, but is **never called**. Needs an extra check at start |
| Old outbox route for such an event | Must be reported at start | The same |
| `Id` and `CreatedAt` of the event | Gone, see below | Stay |
| Work for users | Change each event and its handlers once | Less, but errors are easier to miss |

No code in this repository handles or stores such an event today, and there is no durable event store (*read*).

**Where id and time come from.** If the time is part of the business fact, the event has its own property and gets the value from the command, as `Reserve` in Booking does with the clock. Technical values (stream
position, time of storing, correlation) belong to the record of the store. The [event sourcing guide](../../../docs/development/event-sourcing.md) already plans that record; its sentence that a domain event derives
from `Event` changes. The migration note tells owners of an `IEventStreamStore` that they must store these values themselves.

### Typed ids (Q5)

`Room.Hold` takes three `Guid` in a row, and `Reservation.Reserve` takes four in all. Swapped arguments compile today.

| Id | Typed? | Reason |
|---|---|---|
| `ReservationId`, `HoldId`, `RoomId`, `MaintenanceId`, **`HotelId`** | Yes, in the domains of Availability and Reservations | They stand next to each other in signatures |
| All ids in RoomManagement | No | CRUD |
| Contracts, commands, HTTP | Keep `Guid` | External contracts stay as they are. Otherwise the JSON becomes `{"Value": "…"}` (*run*) |

**`HotelId` and permissions.** The permission system stays on `ScopeDimension<Guid>` and does not dictate the type in the domain. The binding converts at the border, **without a change in `NEvo.Authorization`**:

| Binding of a typed `HotelId` | Filter in the query | Check of one object | Bulk update of the hotel |
|---|---|---|---|
| `r => (Guid)r.HotelId`, with a conversion operator on the id | Works | Works | Refused, as it should be |
| `r => r.HotelId.Value` | **Fails at run time** | Works | Refused |
| A new overload of `Dimension` with a conversion | Works | Works | Refused, but needs new public API without a benefit |

All three were *run*. The guide names the first form.

**Rules of the building block:**

- **Each module defines its own ids.** `RoomId` exists in Availability and in Reservations, because their domains may not know each other. Between modules travels a `Guid`.
- **The text of an id is its value.** The contract of a typed id implements `IFormattable`, which audit, order keys, scope values and string interpolation already use. An audit log then shows the value (*run*).
  `ToString()` and `"text" + id` would still show `HotelId { Value = … }`, so an id overrides `ToString()` in one line. The existing test for `maintenance:{id}` covers Booking.
- **EF Core:** comparing, `Contains`, sorting, `new RoomId(guid)` in a filter and `Id.Value` in the last `Select` work. **`Id.Value` in a `Where` fails at run time** (*run*); the guide has to say so. One generic
  converter serves all typed ids (*run*).

### Repeated code (Q6) and patterns (R4)

Domain services, policies, factories, repositories and specifications need no base class and no marker interface. The guide shows them in **short, independent, compiled examples**
(project `samples/NEvo.Documentation.Samples`), also when Booking does not need them.
The final list with links is part of the API draft (AC11) and the guide (AC12).

| Pattern | Verdict | Reason |
|---|---|---|
| Aggregate root | **Framework**: interface, and an optional base class that collects events | Collecting events would otherwise be written in `Room` and `Reservation` |
| Domain event, handler, mapper, dispatcher | **Framework** | See above |
| Entity | **Framework**, only the interface `IEntity<TId>` (identity), and never required | It takes the place of `IProjectable<TId>`, so there is no additional type. No base class with equality: nothing in Booking compares entities by id |
| Typed id | **Framework**, only the contract and the EF conversion | `HoldId` alone is mapped in three places. The id itself is a `record struct` in the application |
| `Refusal` and its translation | **Framework**: the type in `NEvo.Ddd`, the translation in `NEvo.Messaging.Ddd` | The same in two DDD modules. RoomManagement keeps its own four lines and shows that it can |
| Value object | Application | `record` is enough. The two `Period` types have different rules, so they stay separate |
| Domain service | Application, example in the guide | An ordinary class or static method for a rule that belongs to no single aggregate |
| Domain policy | Application, example in the guide | An interface of the domain with several rules to choose from. It may concern a single aggregate, for example how long a hold is valid |
| Factory | Application, example in the guide | Static methods such as `Reserve` and `Create`, or an ordinary class when creating needs a service |
| Repository | Application, as the small `LoadForChangeAsync` | A generic one would lead around `IAuthorizer` |
| Specification | **Not now**; explained in the guide | `AuthorizedQuery` and LINQ replace its *query* part only. As a business rule that can be combined and named it has its own value, but nothing in Booking needs it |
| `Version++` (15 places) | Application | Forgetting it allows a double booking, but an automatic version must also notice changed claims and maintenance of a room. A mistake there would be worse and harder to see |
| Constructor for EF Core, save that returns `Either` | Application | One to three lines each |

**A use inside one module.** The four maintenance handlers write their audit entry by hand. They can raise a domain event, and one handler class writes the entries. This is the
only natural case in Booking, and the example should not invent others. The dispatch runs inside the audited operation (*read*: audit stage 460), but the entry is then written after the save
instead of before it; that needs a test.

### After the commit (Q7)

**Only integration events.** A handler in memory after the commit loses its work in a crash, which is what the outbox prevents. The consequence: in the monolith, which has no outbox, everything
runs in the transaction, as decided earlier (D7).

## Acceptance criteria coverage

Criteria that no model changes are left out.

| Criterion | A | B | B+C | C | D |
|---|---|---|---|---|---|
| AC1, AC9 opt-in, clean domain | Yes | Yes | Yes | Yes | Yes |
| AC2 rules and events tested without a host | Yes | Yes | Yes | Yes | Yes, simplest |
| AC3 change, handlers and outbox together | Yes, errors as exceptions | Yes | Yes | Yes | Yes |
| AC4 none, one or several to one | Per save: the group depends on when NEvo saves | Per handler | Per call, rest per handler | Per call | Per call |
| AC6 never outside the bounded context | Yes, with the in-process message | The same | The same | The same | The same |
| AC7 a forgotten event is an error | Cannot be forgotten | Cannot be forgotten | **No**: sent at the wrong moment | **Yes**, with the check package, inside a NEvo transaction. Without the package the host does not start | **No** |
| AC15 life of an event | Hard: dispatch inside a save | Yes | Yes | Yes | Yes, but nothing to take off an aggregate |
| R6 same business behaviour | **No** | **No** | Yes, if both explicit calls are there | Yes | Yes |

## Differentiating trade-offs (cost, quality, coupling, DX)

| | A: on save | B: at the end | B+C | C: the handler decides | D: as results |
|---|---|---|---|---|---|
| **Line per command** | None | None | Two of eight handlers in Booking | One: eight handlers in Booking | One, plus passing the list on |
| **Can a reader see the moment?** | No | No | Only where it is explicit | Yes | Yes |
| **Needs EF Core** | Always | Always | Always | Only for the check | No |
| **Works for event sourcing** | No, it has no `DbContext` | Not without a second way in | Yes, by the explicit call | Yes, the executor calls the dispatcher | Yes, it is the same style |
| **Hardest part to build** | Saving again inside a save | Separate lists for nested handlers | The same as B | The check before the commit | Nothing |
| **Change in `NEvo.Messaging`** | In-process message | The same | The same | The same | The same |
| **Other change in existing packages** | None | None | None | Validators in `NEvo.Transactions` | None |
| **Way back** | Hard: the order is hidden | Medium | Medium | Easy: B+C can be added later on the same types | Medium: method signatures change |

**Coupling to watch:**

- The engine asks for validators in every NEvo transaction. Without `NEvo.Ddd.EntityFramework` the list is empty and nothing changes (R1); a test has to prove it.
- `NEvo.Ddd.EventSourcing` gets two more references. It already depends on Messaging, so no new outside dependency arrives.
- The domain projects of Availability and Reservations get `NEvo.Ddd`. The test `ADomain_ReferencesOnlyLanguageExt` becomes a rule per module (F7).

## Evidence & open risks

| Risk | State | What to do |
|---|---|---|
| Check before the commit | *run* in a prototype, also after a rollback in the same scope | Turn the cases above into framework tests, some on SQL Server |
| In-process message: transaction, inbox, `/dispatch`, single error | *run* in a second prototype; the outbox is *read* | Framework test for each of the five rules |
| Old event-sourced events are reported loudly | *run* for an old event class, an old handler and an old outbox route | Turn them into framework tests |
| Audit entries written after the save | *read*: the audit accepts entries until the operation ends | An early test in the Task for Availability |
| A new domain event that nobody maps is silently private | By design (AC4) | Test each mapper; explain it in the guide |
| Event sourcing changes for users outside this repository | *read*: breaking, accepted by the owner | Migration note (R19) |
| Longer transactions and lost races on SQL Server | Races not run | Existing tests with `Category=SqlServer` |
| CI builds the leftover project `tests/NEvo.Ddd.EventSourcing` by its path | *read*: `.github/workflows/dotnet.yml` | Remove both together, or keep both |

**Cost.** Three new packages with tests and documentation, small changes in Transactions and Messaging, and one larger change each in event sourcing and
Booking. Moves and renames should be separate Tasks from changes of behaviour.

## Direction questions for owner

### Answered in the review of 2026-12-30

| Question | Answer |
|---|---|
| Who decides when domain events go out? | The handler, with the check before the commit (C) |
| Do domain events use NEvo's event pipeline? | Yes, in an envelope that must not become a public contract of Messaging |
| Three new packages? | Yes |
| May event-sourced events stop being public by default? | Yes, accepted as a breaking change |
| Typed ids? | Yes, selectively, wherever they improve the domain model. Authorization does not limit them |
| Draft requirements and criteria as they were? | No, first check them against the review. Done, and confirmed at the gate |

### Answered at the architecture gate

These points became visible after those answers. The owner approved the model **as recommended**, so each recommendation below is the answer. The [decisions](decisions.md) list them as D10 to D15.

1. **May `NEvo.Transactions` get a public interface for validators that run before a commit?** It changes the transaction engine, but not its behaviour without validators. Recommended: yes. The alternative is a wrapper around
   `ITransactionProvider`, without a change in the engine.
2. **May `NEvo.Messaging` get the internal "in-process message"?** It changes the transaction rule, the inbox, the choice of transport and `/dispatch`, only for domain events. Recommended: yes, with the narrow rule for `/dispatch`.
3. **Do event-sourced events become plain types?** They lose `Id` and `CreatedAt`, each event class and handler has to be changed once, and an old one stops the start or the build instead of failing silently. Recommended: yes.
4. **Is dispatching without a transaction, or without the check, an error unless the host allows it on purpose?** Only for aggregates that collect their events, not for event sourcing. Recommended: yes.
5. **Three changes of public types:** remove the unused `[DomainEvent]`, replace `IProjectable<TId>` by `IEntity<TId>`, and make `Refusal` a type of the framework. Recommended: yes.
6. **Are the draft requirements R14 to R24 and the acceptance criteria right now?** They were changed and extended after the review. Recommended: confirm them.

## Recommendation

**Model C**, with the decisions above.

**Decision basis**

1. It is the only model that keeps the order of both critical handlers *and* reports a forgotten event. The second half needs the check package and a NEvo transaction.
2. It fits how NEvo works today: explicit save, explicit publish, errors as values.
3. State-based aggregates and event sourcing share the dispatcher and the mapper (R10).
4. It leaves the way to B+C open. If many applications turn out to call the dispatcher only at the end, that can become an option on the same types.

**The price** is one line in each handler that raises events, a public extension point in `NEvo.Transactions`, and one internal concept in `NEvo.Messaging`. The second one belongs to the envelope, not to Model C.

**Rejected:** A, because it changes business behaviour. B, because its rule fails in exactly the handlers where the order matters. B+C, because there a forgotten call goes unnoticed. D, because an event can be
lost silently. Its strengths live on in event sourcing, which keeps returning events as results.
