# Architecture

How Model C is built: which part lives where, what happens at run time, and what happens on failure. Why it was chosen is in the [decisions](decisions.md); signatures and
the list of errors are in the [API draft](api-draft.md).

*Run* means observed in a prototype (a copy of `src` with the new packages; SQLite, and SQL Server where named). *Read* means seen in the source. *Inferred* means not tested yet.

## Chosen structure

**The aggregate collects its domain events. The command handler decides when they go out. The transaction refuses to commit while one is left.**

| Part | Lives in | Job |
|---|---|---|
| `AggregateRoot<TId>` | `NEvo.Ddd` | Keeps the raised events, in order |
| `IDomainEventDispatcher` | `NEvo.Messaging.Ddd` | Takes the events, runs the handlers, asks the mappings and mappers, publishes the result |
| `IDomainEventHandler<T>` | Application | Reacts inside the bounded context, in the transaction of the command |
| `AddIntegrationEventMapping`, `IIntegrationEventMapper<TAggregate>` | Application, in the slice of the domain | Decide what other modules and services hear: a line for one event, or a class that sees all events of the dispatch. Any number of both |
| Domain event message | `NEvo.Messaging.Ddd`, internal | Carries a plain event through NEvo's pipeline |
| In-process message | `NEvo.Messaging`, internal | The mark by which the pipeline knows: never leave the host, never go into the inbox |
| `ITransactionValidator` | `NEvo.Transactions` | General question before a commit: may this transaction commit? Only validates. Knows neither DDD nor EF Core |
| Check for forgotten events | `NEvo.Ddd.EntityFramework`, internal; or of the application, with `AddCustomDomainEventCheck` | A validator that looks at the aggregates of the transaction |

**Event sourcing uses the same dispatcher and mapper**, but no base class, no check and no rule about transactions: its executor gets the events as a result and cannot forget them.

### Changes in existing packages

| Package | Change |
|---|---|
| `NEvo.Transactions` | The engine asks the validators before the commit. Without validators it does what it does today. A minimal internal store-type seam (exposed via `InternalsVisibleTo` to `NEvo.EntityFramework` and `NEvo.Messaging.Ddd`, zero new public API and no DDD/EF knowledge) lets startup validation find unchecked transactional stores (D40) |
| `NEvo.Messaging` | The internal in-process message, and its effect in seven places (next section). `DomainEventAttribute` removed |
| `NEvo.Messaging.Web` | **No code change.** `/dispatch` reads messages through the envelope mapper of `NEvo.Messaging`, which refuses |
| `NEvo.EntityFramework` | `InternalsVisibleTo` for the check, and an internal list of the registered contexts |
| `NEvo.Ddd.EventSourcing` | Executor calls the dispatcher; events are plain types; validation at start |

**The in-process message inside `NEvo.Messaging`:**

| Place | Behaviour for an in-process message | State |
|---|---|---|
| Choice of the execution mode | Always sequential, whatever the host configured | *run* |
| Sequential strategy | Stops at the first failing handler, also without a transaction | *run* with a transaction; without one *inferred* |
| Transaction policy | **Always joins the transaction of the caller**, whatever the host set as `DefaultSequentialEventPropagation`. Without an active one it opens its own, if the host has transactions | *run* with `Suppress`, `RequiresNew` and `Supports` as the host default |
| Inbox, message and handler level | Skipped | *run* |
| Handler call | The handler gets the event, not the envelope | *run* |
| Envelope mapper, both directions | Refuses. This covers `/dispatch`, the outbox and REST dispatch | *run* for `/dispatch`; the others *read* |
| Telemetry | Shows the type of the event, not of the envelope | *inferred* |

The dispatcher calls the message processor of the host directly and never asks for a transport. So even a host that sends all its events to an outbox cannot send a domain event.

## Package boundaries & dependencies

```mermaid
flowchart TD
    Ddd["NEvo.Ddd (new)<br/>no dependency"]
    MDdd["NEvo.Messaging.Ddd (new)"] --> Ddd
    MDdd --> Msg[NEvo.Messaging] --> Tx[NEvo.Transactions]
    DddEf["NEvo.Ddd.EntityFramework (new)"] --> Ddd
    DddEf --> Ef[NEvo.EntityFramework] --> Tx
    Es[NEvo.Ddd.EventSourcing] --> Ddd
    Es --> MDdd
    Es --> Cqrs[NEvo.Messaging.Cqrs] --> Msg
```

- **`NEvo.Ddd` references nothing**, neither a project nor a package. A domain project that uses it takes nothing else.
- `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework` do not know each other. An internal marker interface in `NEvo.Ddd` tells the first that the check of the second is registered. `DomainEventConfigurationException` and `UndispatchedDomainEventsException` live in `NEvo.Ddd`, so every package and every check of an application throws the same types.
- The names follow the [naming rule](../../../docs/development/package-boundaries.md#naming-rule): `NEvo.<Host>.<Capability>` and `NEvo.<Capability>.<Store>`. No existing rule is broken.
- No new external package.

**Booking after the change:**

| Project | References |
|---|---|
| `Availability.Domain`, `Reservations.Domain` | `NEvo.Ddd`, LanguageExt |
| `RoomManagement.Domain` | LanguageExt only, as today. It keeps its own `Refusal` |
| `Availability`, `Reservations` | Additionally `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework` |
| `RoomManagement`, all `*.Contracts`, hosts, UI | Unchanged |

`ADomain_ReferencesOnlyLanguageExt` becomes a rule per module: the two rich domains may reference `NEvo.Ddd` and nothing else, RoomManagement must not reach any DDD package. A second test keeps domain
events out of the contracts projects.

**Private to the bounded context.** In Booking a bounded context is a module. A module references its own domain and only the contracts of others, so no other module can name the type of a domain event. NEvo
does not compare modules at run time, because it does not know what a module is.

## Runtime flow & invariants

```mermaid
sequenceDiagram
    participant H as Command handler
    participant D as Dispatcher
    participant I as Domain event handlers
    participant M as Mappings and mappers
    participant P as IEventPublisher
    participant T as Transaction
    participant V as Validators
    H->>H: change the aggregate, save
    H->>D: DispatchAsync(aggregate)
    loop until the aggregate has no new event (at most 32 rounds)
        D->>D: take the waiting events off the aggregate
        D->>I: each event, in order, to all its handlers
    end
    D->>M: all events of this call, and the aggregate
    M-->>D: none, one or several integration events
    D->>D: end running dispatch for this aggregate
    D->>P: publish each (outbox, or in-process in the monolith)
    D-->>H: Right
    H-->>T: Right
    T->>T: save open changes
    T->>V: may I commit?
    V-->>T: Right: commit. Left: roll back
```

**Rules that always hold**

| # | Rule | Evidence |
|---|---|---|
| I1 | Events are handled in the order they were raised, one after the other. Each goes to all its handlers before the next one starts | *run* |
| I2 | Events leave the aggregate when a round starts, before its first handler. They are never put back, not even after a failure | *run* |
| I3 | A new event on the **same** aggregate joins the running dispatch. Mappings and mappers run **once**, at the end, and a mapper sees all events of the call | *run* |
| I4 | A handler that dispatches the aggregate **that is being dispatched** while its domain events are being handled joins the running dispatch: its call returns success at once, and the outer dispatch handles the new events. Once the mapper finishes and integration events are being published, the running dispatch for that aggregate has ended, so a dispatch during in-process publishing starts a new group of its own (still in the same transaction). The 32-round loop guard counts rounds within a single dispatch call only, not across separate groups started from integration event handlers | *run*, both phases: `Dispatch_HandlerDispatchesTheSameAggregate_ReturnsAtOnceAndTheOuterDispatchHandles` covers the first, `Dispatch_IntegrationHandlerDispatchesTheSameAggregate_StartsAGroupOfItsOwn` the second |
| I5 | A handler that changes **another** aggregate dispatches that one itself, as a group of its own. If it forgets, the check reports it | *run* |
| I6 | A second dispatch of the same aggregate finds nothing and does nothing. New events since then form a new group | *run* |
| I7 | Handlers of domain events work in the transaction and the `DbContext` of the command. Nobody can configure that away | *run* |
| I8 | A domain event never leaves the host and is never stored in the outbox or the inbox | *run* for the inbox and `/dispatch`, *read* for the outbox |

**The group for a mapper is one dispatch call.** Splitting the call can change the result of a mapper that joins events: twenty `StockMoved` become one `StockLevelChanged`, but dispatched one by one they become
twenty. The guide says: dispatch once, unless something must happen in between. Events announced with a single line (`AddIntegrationEventMapping`) are not affected.

**What an aggregate announces** is the sum of everything registered for it, from wherever it was registered (D34 to D36):

| Question | Answer | Evidence |
|---|---|---|
| Which registrations count? | Those of the class of the aggregate **and of all its base classes**. A derived class only adds. A base class never gets what a derived class registered | *run*, in both styles |
| What about the states of an event-sourced aggregate, such as `ApprovedDocument` of `Document`? | Events are dispatched for the aggregate that the command names, `Document`. A mapping or mapper for a class derived from an aggregate registered with `AddEventSourcing` would never run: **the host does not start**, and the error names the aggregate to use | *run* |
| In which order? | 1. Mappings, in the order the events were raised. For one event: base class first, then order of registration. 2. Mappers: base class first, then order of registration | *run*, with both orders of registration |
| What follows from this order? | The result of a mapper can come after the result of a mapping that belongs to a **later** domain event. An order that is placed and cancelled in one dispatch would announce `OrderWasCancelled` before `OrderWasPlaced`, when the first is a mapping and the second a mapper. When a receiver depends on the order, one mapper announces both | *run* |
| What does a mapping see? | One event; if it asks for it, also the aggregate as it is when all handlers are done | *run* |
| What if only events are dispatched, without an aggregate? | An event-sourced aggregate cannot register a mapping that asks for the aggregate: it does not compile. If an aggregate that collects events is dispatched by its events only, the dispatch fails with `DomainEventConfigurationException` and nothing is published | *run*, both |
| What is refused? | The same mapping (aggregate, domain event, integration event) or the same mapper twice, also across base and derived class: it would be published twice. The error names both classes | *run* |
| What if a mapping or a mapper returns null? | The dispatch fails before anything is published, and the error names the mapping or the mapper. A condition belongs in a mapper, which leaves the event out | *run* |

All of it stands in the slices of the module, and the module registers itself with one call.

### Order in the Booking handlers

The order that exists today stays (R6). Handlers save first, so that an own error or a lost race is found before another module is asked.

| Command | Order | Domain events | Integration event |
|---|---|---|---|
| `ReserveRoom` | save, `HoldRoom` | None | None |
| `ChangeReservationPeriod` | save, `HoldRoom`, **then dispatch**. If the dispatch fails, the new hold is released | `HoldGivenUp` for an earlier proposal | `PeriodGivenUp` |
| `WithdrawPeriodChange` | save, dispatch | `HoldGivenUp` | `PeriodGivenUp` |
| `ConfirmReservation` | save, **dispatch, then** `ConfirmClaim` | `HoldGivenUp` for the old period | `PeriodGivenUp` |
| `CancelReservation` | save, dispatch | `Cancelled`, which ends every hold (D32) | `ReservationCancelled` |
| The four maintenance commands | save, dispatch | `MaintenancePlanned`, `-Changed`, `-Completed`, `-Cancelled` | None. One handler class writes the audit entry |

The audit entry is now written after the save instead of before it, still inside the audited operation, whose records are stored when the operation ends (*run*: `MonolithMaintenanceAuditTests.PlanMaintenance_EntryRecordedAfterTheSave_IsStoredWithTheCommit`).

### Typed ids

- **Each module defines its own ids**, `HotelId` included. Contracts, commands, HTTP and RoomManagement keep `Guid`; a handler converts at the border.
- The permission binding casts to `Guid`: `r => (Guid)r.HotelId`. It works in queries, in the check of one object and in bulk updates, without a change in `NEvo.Authorization` (*run*).
- `Id.Value` inside a `Where` fails at run time (*run*). Compare ids instead.
- `ITypedId` does not implement `IComparable`: `OrderBy(x => x.Id)` translates in EF Core queries via the value converter, but sorting an in-memory collection throws `InvalidOperationException` and must sort by `.Value` (for example `ScreenReservationQueries.WaitingPageAsync` in Booking) (*run* by reviewer).
- The column stays the same, so no migration is needed (*inferred*; the tests for pending model changes prove it).

## Failure & transaction semantics

### When a dispatch fails

| Situation | Result | Evidence |
|---|---|---|
| **The third of five handlers fails** | The fourth and fifth do not run, neither do later events, the mapper or the publishing. The dispatch returns the error | *run* |
| **The caller ignores the error** | Nothing is committed. The command ends with `TransactionAbortedException`, the cause inside | *run*, for a handler and for the mapper |
| A domain event handler refuses | The refusal arrives unwrapped, so HTTP answers 409 | Unwrapped: *run*. 409: *read* |
| Publishing integration events (`IEventPublisher`) fails | The publisher's error passes through unchanged (not unwrapped to 409; in the monolith an in-process integration handler error stays `AggregateException` as today). Transaction is marked for rollback | Settled by D27/F18 |
| Events that cause events without end | Error after 32 rounds within one dispatch call (a new dispatch started from an in-process integration event handler starts its own counter) | *run* for single dispatch |
| Cancelled | `OperationCanceledException`, rolled back | *run* |
| **Retry of the transaction** | Every attempt has a new scope, loads new aggregates and raises its events again. Only the last attempt is stored | *run*, also on SQL Server |

**After any failed dispatch the transaction can only roll back.** The dispatcher marks it itself, because the error may come from the mapper or from the publisher, not only from a handler. NEvo marks the transaction
today when an ordinary handler fails, but **not** when a handler with its own transaction (`RequiresNew`) fails. That is why such handlers of domain events stop the start.

### The check before the commit

The engine does this in the scope that opened the transaction, once per attempt:

1. The operation succeeded: save the open changes, so that the validators see the final state.
2. Ask each validator. The first error marks the transaction for rollback and becomes the result.
3. The operation or a validator failed: call `Abandon` on every validator, then roll back.

**A validator only validates** (D38). It reads, answers yes or no, and has no other effect: changes it made after step 1 would be checked by nobody, and a message it sent could not be taken back.

| | Rollback of the local transaction | Compensation between systems |
|---|---|---|
| What it undoes | Everything stored in this transaction: changes and outbox rows | Work another system has already committed |
| Who starts it | The engine, when the operation or a validator fails. `Abandon` only lets a validator forget its notes | The application, with a message or a process of its own. In Booking: `ReleaseHold`, sent by the handler that asked for the hold |
| Part of this work | Yes | No, a non-goal |

The check for forgotten events notes every aggregate when a context saves (a deleted one disappears from the change tracker at that moment), and looks at the notes and at the trackers of all contexts of the transaction.

| Case | Result | Evidence |
|---|---|---|
| Forgotten event of an aggregate that is new, only added, loaded and unchanged, or **deleted** | Error, nothing stored | *run*, deleted also on SQL Server |
| Several `DbContext` types, forgotten in the second | Error, nothing stored | *run*, both databases |
| `ITransactionalExecutor`, with a closure or a service | Error, nothing stored | *run* |
| A nested command forgets | Error, everything rolled back | *run* |
| A nested command runs while an event of the outer one waits | No false alarm: only the scope that opened the transaction asks | *run* |
| `RequiresNew` runs while an event of the outer transaction waits | No false alarm, both commit | *run* on SQL Server |
| `RequiresNew` forgets and the outer handler ignores the error | Only the inner transaction is rolled back, which is what `RequiresNew` means | *run* on SQL Server |
| **An operation fails, and the next one runs in the same scope** | No false alarm, and no event of the failed one is published | *run*, for a returned error and for an exception |

**Notes belong to one transaction and end with it, also after a rollback.** `Abandon` also takes the waiting events off the aggregates: their change was rolled back, so the events never happened. NEvo clears the
change tracker of a rolled back transaction anyway (*read*), so the next operation loads fresh objects. An object of a failed operation must not be used again.

**What the check does not see.** The guide has to say this:

- an aggregate that no `DbContext` tracks or has saved, for example one loaded with `AsNoTracking`, or one kept in another store,
- work outside a NEvo transaction, or a transaction opened directly on the EF coordinator,
- a host in which nothing of this is registered. Aggregates work there, but nobody dispatches and nobody checks,
- pooled `DbContext` types, which are not supported.

Any transactional `DbContext` storing `IDomainEventSource` aggregates without `AddDomainEventCheck<TDbContext>()` is caught at startup (and on first dispatch without a Generic Host) even when `AddCustomDomainEventCheck<TValidator>()` is registered (D40).

**Aggregates in another store** (D37). The application writes its own check, an `ITransactionValidator`, and registers it with `AddCustomDomainEventCheck<TValidator>()`. The repository notes the aggregates it loads or
saves; the check reports those that still have events, and takes the events off in `Abandon`. The host then starts without the EF Core check, and a host with both kinds of stores registers both (*run* with a
repository in memory; the code is in the [API draft](api-draft.md#a-check-for-another-store)). The engine asks validators in the scope that opened the transaction. A repository of a nested scope must therefore share its notes,
for example by `TransactionId`, as the EF Core check does it.

### Which rules apply to which style

| Rule | Aggregate that collects events | Event-sourced aggregate |
|---|---|---|
| Dispatch needs an active transaction | Yes, unless `RequireTransaction = false` | No. Documents.Api has no transactions and works unchanged (*run*) |
| The host needs a check, the one for EF Core or its own | Yes, unless `RequireUndispatchedEventCheck = false` | No (*run*) |
| Every context that stores such aggregates has the check | Yes, as soon as one context has it | – |
| No handler with its own transaction, no handler or outbox route of the old form | Yes | Yes |
| No mapping or mapper for a class derived from the aggregate | – (they add up) | At start, for every aggregate registered with `AddEventSourcing` |
| An event that derives from `Event` is refused | At the dispatch | At start, for every aggregate registered with `AddEventSourcing`, and by the executor before it stores anything |

**How the host knows:** `AddDomainEvents()` switches on the rules for aggregates that collect events. `AddEventSourcing()` registers the same dispatcher without them. A host may use both.

**Event sourcing on failure.** The stream is stored before the events are dispatched, as today. If a handler fails, the command returns the error, but events in a store outside the transaction **stay stored** (*run* with the
in-memory store). A durable store has to take part in the NEvo transaction; that is outside this work.

### In the two deployment models

| | Monolith | Services |
|---|---|---|
| Domain event | Same transaction | Same transaction |
| Integration event | Handled in the same transaction. Failure rolls back everything (D7 of the Booking specification) | Stored in the outbox in the same transaction, delivered later, repeated until it arrives |
| After the commit | Nothing runs | The outbox worker |

## Documentation & verification impact

### Documentation

| Document | Change |
|---|---|
| **New:** `docs/usage/domain-driven-design.md` | When to use DDD and when not; the building blocks; host-level `DomainEventOptions`; life of an event; integration events from the simplest case (one line), through leaving events out and several results of one event, to joining them, with the split example and the limit of one dispatch; when a mapping should ask for the aggregate; the order between mappings and mappers, and what to do when it matters; base and derived aggregates, and states in event sourcing; registration in the slice; a check for another store, which does not cover EF Core; typed ids and their limits (including in-memory sorting); what the check does not see; every pattern of R4 with a verdict and a compiled example |
| **New:** package references `NEvo.Ddd.md`, `NEvo.Messaging.Ddd.md`, `NEvo.Ddd.EntityFramework.md` | |
| `docs/development/package-boundaries.md`, `architecture-overview.md`, `docs/reference/packages/classification.md` | New packages in the graph. `NEvo.Ddd` references nothing. The sentence that event sourcing should not drive refactoring |
| `docs/development/event-sourcing.md`, `docs/usage/event-sourcing.md`, reference of `NEvo.Ddd.EventSourcing` | Events are plain and private; the mapper; where id and time come from; migration note |
| `docs/development/extension-points.md`, `transaction-model.md`, `docs/usage/transactional-execution.md`, reference of `NEvo.Transactions` | `ITransactionValidator`: validates only; rollback is local and is no compensation |
| `docs/development/messaging-pipeline.md`, `processing-model.md`, `inbox-outbox.md`, `failure-semantics.md`, reference of `NEvo.Messaging` | The in-process message, and the failure table above |
| `docs/usage/events.md`, `cross-service-messaging.md`, `troubleshooting.md`, `choosing-packages.md` | Domain event or integration event; the new errors; when to take which package |
| `docs/usage/example-app-walkthrough.md`, `WALKTHROUGH.md` of the Documents example | Changed code; RoomManagement as the CRUD module without DDD |
| `docs/development/testing-strategy.md` | Naming and phases (R8), new test projects |
| `docs/development/coding-conventions.md` | New section "Readable code" with principles (D30). The text is in [Readable code](code-readability.md#the-principles) |
| `docs/project/known-issues.md` | Record that `/dispatch` accepts `[PrivateMessage]` (deferred outside code scope by D11/R1) |
| `README.md` (repository root) | Update package count (21 to 24), add the three new DDD packages to the Packages tables, and update `NEvo.Ddd.EventSourcing` and Roadmap |
| `examples/Concepts/NEvo.Examples.Concepts` | Domain service, policy, factory, specification and value object, independent of Booking; a shop that shows the ways to announce events (consolidated from `samples/`, D41) |

### Verification

New test projects: `NEvo.Ddd.Tests`, `NEvo.Messaging.Ddd.Tests`, `NEvo.Ddd.EntityFramework.Tests`. All names follow `UnitOfWork_StateUnderTest_ExpectedBehavior`, with visible phases.

| What | How | Criteria |
|---|---|---|
| Hosts without DDD | Existing tests of Transactions, Messaging and both EF packages stay unchanged and pass; a test that no DDD assembly is loaded | AC1, AC16 |
| Rules and events of the aggregates | Unit tests of the Booking domain projects, `DomainEvents.Should().Equal(...)` | AC2 |
| Life of an event | One test per rule I1 to I8 (including I4 during publishing) and per row of the failure table (including D27 publisher error preservation) | AC3, AC15 |
| Integration events | None, one and several events; one and two dispatches; several mappings of one event; with and without the aggregate; mappings and mappers together, and their order; base and derived aggregate, registered in both orders; every refused registration (D28, D36); null from a mapping and from a mapper; both styles, with a base class and a state of an event-sourced aggregate | AC4 |
| In-process message | One test per row of its seven-row table, with host defaults that would break it | AC6 |
| Validators | One test per row of the check table, some with `Category=SqlServer`; a validator that throws; two validators; none; a check of the application without EF Core (D37) | AC7, AC16 |
| Errors at start & registration | One test per row of the start/registration table in the [API draft](api-draft.md#di-registration--configuration), asserting `DomainEventConfigurationException` | AC7, AC14 |
| Event sourcing | Existing tests with migrated events; old event class, handler and route are reported | AC14 |
| Typed ids | Filter, permission scope in a query and on one object, audit, order key, text; JSON of the contracts | AC17 |
| Readable code | Each change of the [list](code-readability.md#all-changes) is made; the existing tests pass, and only the [named ones](code-readability.md#tests-that-change) change; the reviewer judges whether the code can be followed, with the principles as a help and the [checklist](code-readability.md#checklist-for-the-final-review) as the agenda | AC18 |
| Booking | All scenarios in both setups; pending model changes; references of the projects | AC5, AC8, AC9, AC10 |

### Suggested order of work

Each step leaves the build green. Moves are separate from changes of behaviour.

1. `ITransactionValidator` in `NEvo.Transactions`.
2. `NEvo.Ddd`, and event sourcing takes its types from there (move only).
3. The in-process message and `NEvo.Messaging.Ddd`.
4. `NEvo.Ddd.EntityFramework`.
5. Event sourcing uses the dispatcher; events become plain.
6. Booking: Reservations, then Availability. The test for audit entries after the save comes first in Availability.
7. The refinements of the reviews, in the [Tasks listed there](code-readability.md#preparing-the-fix): the mapping API with the custom check, the readability of the framework with the guideline, then Booking and
   Documents. Steps 1 to 6 are implemented; this one comes before the rest, because samples and guides copy the code.
8. Tests of Booking by the new standard, samples, guide. The final review goes through the [checklist](code-readability.md#checklist-for-the-final-review).

### Risks that remain

| Risk | What to do |
|---|---|
| Races on SQL Server with the longer transaction | Existing tests with `Category=SqlServer`, both setups |
| A new domain event that nobody maps is silently private | By design. A test of what each module announces; the guide says so |
| Users of event sourcing outside this repository: a receiver in another host hears nothing after the upgrade | Migration note |
| CI builds the leftover project `tests/NEvo.Ddd.EventSourcing` by its path | Deferred outside this Specification (CI kept untouched per owner decision) |
