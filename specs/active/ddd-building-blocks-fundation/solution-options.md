# Solution options

**Decision needed:** when does a domain event leave the aggregate, and who decides that moment (Q3)? The other open questions of the
[overview](overview.md#open-questions) are answered in [Decisions that hold for every model](#decisions-that-hold-for-every-model).

**Recommendation:** Model C. The aggregate collects its events, the command handler says when they go out, and the transaction refuses to commit
while an event is left. The owner decides at the architecture gate.

- **The moment of dispatch is a business rule in Booking.** `ChangeReservationPeriod` needs the events *after* its call to Availability,
  `ConfirmReservation` needs them *before*. One automatic moment cannot serve both.
- **A domain event is a plain C# type.** NEvo's existing event pipeline handles it, inside the command's transaction.
- **An integration event is made by a mapper** that sees all events of one dispatch, so several can become one. Event sourcing uses the same mapper.

In this document, *run* means observed in a temporary program against the current code, on SQLite; *read* means seen in the source or
documentation; *inferred* means a conclusion that nothing has tested yet. F, R, AC and Q numbers are those of the overview.

## Existing solutions & framework constraints

| Need | Already there | Missing |
|---|---|---|
| Value objects | C# `record` with a private constructor and `Create`, as `Period` does | Nothing |
| Run handlers in the command's transaction, in order | `IEventPublisher` with `SequentialEventProcessingStrategy`. A failing handler rolls everything back | It accepts only types that derive from `Event` |
| A new kind of handler | `IMessageHandlerFactory`, the documented extension point. Event sourcing uses it | Nothing. A plain domain event was handled through it without a change in NEvo (*run*) |
| Keep an event inside the host | `[PrivateMessage]`, `[DomainEvent]` | `/dispatch` ignores both: a private event sent there returned 200 and its handler ran (*run*, confirms F3) |
| Reliable delivery, order, repeated messages | Outbox delivery, `[PartitionKey]`, inbox | Nothing |
| Collect events in an aggregate, map them to integration events, notice a forgotten one | Nothing | **This is the new part** |
| Stop a commit | The coordinator commits only without an error and without a rollback mark. Lifecycle observers run too late and cannot change a result | A check just before the commit |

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

All four use the same event type, pipeline, mapper and packages. They differ in **where the events wait and who sends them out**.

| Model | Events wait in | They go out | Known from |
|---|---|---|---|
| **A: on save** | The aggregate | In an EF interceptor, with every `SaveChanges` | Many .NET templates; [eShop](https://learn.microsoft.com/en-us/dotnet/architecture/microservices/microservice-ddd-cqrs-patterns/domain-events-design-implementation) dispatches in its save method too |
| **B: at the end of the handler** | The aggregate | In a NEvo middleware, after the handler succeeded | Unit-of-work middleware |
| **C: the handler decides** | The aggregate | Where the handler calls the dispatcher. A check before the commit finds forgotten ones | NEvo's explicit `SaveChanges` and `PublishAsync` |
| **D: events as results** | Nowhere. The aggregate method returns them | Where the handler passes them to the dispatcher | `NEvo.Ddd.EventSourcing` today |

### The two handlers that decide

| Step order that must stay | Reason | A | B | C | D |
|---|---|---|---|---|---|
| **Change period:** save, `HoldRoom`, *then* give up the earlier proposal | Otherwise the monolith accepts a period that shares a day with the earlier proposal, and the services refuse it (run in the [earlier Specification](../../archive/update-example-app-to-real-business-case/architecture.md), tested by `AnotherChange_GivesUpTheEarlierProposal_UnlessTheyShareADay`) | **Broken** | Kept | Kept | Kept |
| The same handler, when storing the event fails | `HoldAsync` releases the new hold today | – | **Lost**: the handler is already over, so the hold stays until its time ends | Kept | Kept |
| **Confirm:** save, give up the old period, *then* `ConfirmClaim` | A failing outbox is found before Availability makes the claim firm | Kept | **Broken** without an extra early call | Kept | Kept |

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
    D->>I: each event, in order
    D->>M: all events of this call
    M-->>D: none, one or several integration events
    D->>P: publish them (outbox, or in-process in the monolith)
    H-->>T: success
    T->>T: an event left? then error and rollback
```

**What the check covers.** Every aggregate that a `DbContext` of the NEvo transaction saved or tracks, deleted ones included. A deleted aggregate
disappears from the change tracker with the save while its events are still on the object (*run*), so the check has to note aggregates when they are saved.
It cannot see an aggregate that was never attached to a context, or work outside a NEvo transaction.

**Events of handlers.** A domain event handler that changes another aggregate dispatches the events of that one itself. The same check applies.

In the program, a forgotten dispatch ended in an error and no stored row, and so did a failing domain event handler (*run*).

### Why not the others

- **A: on save.** Breaks the change of a period. An interceptor cannot return `Either`, so it has to throw. NEvo also saves by itself before each nested
  message, so events would go out at a moment nobody wrote down.
- **B: at the end.** The best comfort: nothing to call and nothing to forget. But both Reservations handlers that call another module need an exception to
  the rule, and these are the two where the order matters. It also needs a separate list of events per handler, because nested commands share the context.
- **D: events as results.** The cleanest domain: no base class, no hidden list, the same style as event sourcing. But C# does not complain about an unused
  result, so a forgotten event is lost silently. That fails R17 and AC7.

## Decisions that hold for every model

### Packages (Q1)

| Package | Contains | References | Used by |
|---|---|---|---|
| **`NEvo.Ddd`** (new) | Domain event, aggregate root, typed id, refusal | LanguageExt at most | Domain projects, event sourcing |
| **`NEvo.Messaging.Ddd`** (new) | Dispatcher, domain event handlers, mapper, translation of refusals | `NEvo.Ddd`, `NEvo.Messaging` | Modules with DDD, event sourcing |
| **`NEvo.Ddd.EntityFramework`** (new) | Check before the commit, conversion of typed ids | `NEvo.Ddd`, `NEvo.EntityFramework` | Hosts and modules with EF Core |
| `NEvo.Ddd.EventSourcing` | As today | Now also `NEvo.Ddd` and `NEvo.Messaging.Ddd` | – |

The names follow the rule in [package boundaries](../../../docs/development/package-boundaries.md#naming-rule). One package for everything would bring
Messaging and EF Core into every domain project (against R18). `IAggregateRoot<TId>` moves to `NEvo.Ddd`. `IAggregateRepository` stays: it loads streams and versions,
which only event sourcing has.

### What a domain event is (Q2)

| Option | For | Against |
|---|---|---|
| **Plain type, carried through the pipeline in a private envelope** (recommended) | Domain without Messaging. Events compare by value, so a test can say `Should().Equal(new HoldGivenUp(...))`. Existing registration, telemetry and transaction rules | One small envelope type, and the three rules below |
| Plain type with a dispatcher of its own | Smallest code. An event can never reach `/dispatch` or the inbox, because it is no message | A second mechanism next to `IEventPublisher` (against R5), without telemetry and middleware |
| Derives from `Event` | Nothing new to build | Messaging in the domain (against R18). Events never compare equal (*run*) |
| Move `Event` to a new small package | Keeps one event type | Every domain event still has a message id and a clock. Moves types that every NEvo application uses |

The envelope needs three rules, each with a test:

1. **Always sequential.** A host may set parallel as its default, and parallel handlers run outside the transaction.
2. **No inbox row.** With the setup of the Booking services, one private event writes two inbox rows today (*run*). An event inside one transaction cannot arrive twice.
3. **A single error stays itself.** A refusal from an event handler arrives as an `AggregateException` (*run*), which HTTP answers with 500 and not 409 (*read*).

The unused `[DomainEvent]` attribute is removed, so that the name has one meaning. `[PrivateMessage]` stays for applications without DDD.
**`/dispatch` refuses every private message**, whichever model is chosen (R16).

### From domain events to integration events (Q4)

**The group is one dispatch call.** One mapper per aggregate sees all events of the call and returns none, one or several integration events. An event it does not
mention stays private.

```csharp
// Not binding. Cancelling gives up up to two holds; other modules hear one event, as today.
public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) =>
    raised.OfType<Cancelled>().SingleOrDefault() is { } cancelled
        ? [new ReservationCancelled(cancelled.Reservation.Value)]
        : raised.OfType<HoldGivenUp>().Select(e => new PeriodGivenUp(e.Reservation.Value, e.Hold.Value));
```

| Option | Verdict |
|---|---|
| **A mapper that sees the group** | Recommended: the only one that joins several events. Plain code, tested without a host |
| Declared pairs (`Map<X>().To(...)`) | Shorter for one to one, but cannot join. Not added |
| A domain event handler that publishes | Always possible, needs nothing new. For the rare case that needs a database query |
| Group per command | Needs the list per handler of model B, and crosses modules in the monolith |

**Event sourcing.** The executor publishes every event directly today (F4). It will call the same dispatcher after the append, and the group is the events of one
decision. Consequences: aggregate events no longer derive from `Event`, `IEventHandler<DocumentApproved>` becomes a domain event handler, and nothing is public without
a mapper. No code in this repository handles such an event today (*read*).

### Typed ids (Q5)

`Room.Hold` takes three `Guid` in a row, and `Reservation.Reserve` takes four in all. Swapped arguments compile today.

| Id | Typed? | Reason |
|---|---|---|
| `ReservationId`, `HoldId`, `RoomId`, `MaintenanceId` | Yes, inside the domains of Availability and Reservations | They stand next to each other in signatures |
| `HotelId` | No | It is the value that permissions are bound to (`ScopeDimension<Guid>`) |
| All ids in RoomManagement | No | CRUD |
| Contracts, commands, HTTP | Keep `Guid` | Otherwise the JSON becomes `{"Value": "…"}` and texts become `TypedId { Value = … }` (*run*) |

So five of the six places in F5 do not change, and neither does the UI. With EF Core, comparing, `Contains`, sorting, `new RoomId(guid)` in a filter and `Id.Value` in the
last `Select` work. **`Id.Value` in a `Where` fails at run time** (*run*); the guide has to say so. One generic converter serves all typed ids (*run*).

### Repeated code (Q6) and patterns (R4)

The final list with links to code is part of the API draft (AC11) and the guide (AC12).

| Pattern | Verdict | Reason |
|---|---|---|
| Aggregate root | **Framework** | Collecting events would otherwise be written in `Room` and `Reservation` |
| Domain event, handler, mapper, dispatcher | **Framework** | See above |
| Typed id | **Framework**, only the contract and the EF conversion | `HoldId` alone is mapped in three places. The id itself is a `record struct` in the application |
| `Refusal` and its translation | **Framework**: the type in `NEvo.Ddd`, the translation in `NEvo.Messaging.Ddd` | The same in two DDD modules. RoomManagement keeps its own four lines and shows that it can |
| Value object | Application | `record` is enough. The two `Period` types have different rules, so they stay separate |
| Entity base class | **Not added** | No code in Booking compares entities by id |
| `Version++` (15 places) | Application | Forgetting it allows a double booking, but an automatic version must also notice changed claims and maintenance of a room. A mistake there would be worse and harder to see |
| Constructor for EF Core, save that returns `Either` | Application | One to three lines each |
| Factory | Application | Static methods such as `Reserve` and `Create` |
| Domain service, policy | Application, explained in the guide | Booking has no rule across aggregates that needs one |
| Repository | Application, as the small `LoadForChangeAsync` | A generic one would lead around `IAuthorizer` |
| Specification | **Not recommended** | `AuthorizedQuery` and LINQ already do this |

**A use inside one module.** The four maintenance handlers write their audit entry by hand. They can raise a domain event, and one handler class writes the entries. This is the
only natural case in Booking, and the example should not invent others. The dispatch runs inside the audited operation (*read*: audit stage 460), but the entry is then written after the save
instead of before it; that needs a test.

### After the commit (Q7)

**Only integration events.** A handler in memory after the commit loses its work in a crash, which is what the outbox prevents. The consequence: in the monolith, which has no outbox, everything
runs in the transaction, as decided earlier (D7).

## Acceptance criteria coverage

Criteria that no model changes (AC8, AC10 to AC14) are left out.

| Criterion | A | B | C | D |
|---|---|---|---|---|
| AC1, AC9 opt-in, clean domain | Yes | Yes | Yes | Yes |
| AC2 rules and events tested without a host | Yes | Yes | Yes | Yes, simplest |
| AC3 change, handlers and outbox together | Yes, errors as exceptions | Yes | Yes | Yes |
| AC4 none, one or several to one | Per save: the group depends on when NEvo saves | Per handler | Per call | Per call |
| AC5 delivery later, repeated delivery | Yes, existing outbox and inbox | The same | The same | The same |
| AC6 never outside the host | With the change of `/dispatch` | The same | The same | The same |
| AC7 a forgotten event is an error | Cannot be forgotten | Cannot be forgotten | **Yes, by the check** | **No** |
| R6 same business behaviour | **No** | Only with exceptions to the rule | Yes | Yes |

## Differentiating trade-offs (cost, quality, coupling, DX)

| | A: on save | B: at the end | C: the handler decides | D: as results |
|---|---|---|---|---|
| **Line per command** | None | None, one in special cases | One: eight handlers in Booking | One, plus passing the list on |
| **Can a reader see the moment?** | No | No, only the special cases | Yes | Yes |
| **Needs EF Core** | Always | Always | Only for the check | No |
| **Works for event sourcing** | No, it has no `DbContext` | Not without a second way in | Yes, the executor calls the dispatcher | Yes, it is the same style |
| **Hardest part to build** | Saving again inside a save | Separate lists for nested handlers | The check before the commit | Nothing |
| **Change in existing packages** | None | None | A small hook in `NEvo.EntityFramework` before the commit | None |
| **Way back** | Hard: the order is hidden | Medium | Easy: B can be added later on the same types | Medium: method signatures change |

**Coupling to watch:**

- The hook runs for every NEvo transaction. Without `NEvo.Ddd.EntityFramework` nothing is registered and nothing changes (R1); a test has to prove it.
- `NEvo.Ddd.EventSourcing` gets two more references. It already depends on Messaging, so no new outside dependency arrives.
- The domain projects of Availability and Reservations get `NEvo.Ddd`. The test `ADomain_ReferencesOnlyLanguageExt` becomes a rule per module (F7).

## Evidence & open risks

| Risk | State | What to do |
|---|---|---|
| Hook before the commit in `EfTransactionCoordinator` | *inferred*. The program used a middleware instead, which does not see work of `ITransactionalExecutor` | Design it in the next step. Test with and without DDD, nested commands and retries |
| Audit entries written after the save | *inferred* that the audit accepts it | An early test in the Task for Availability |
| A new domain event that nobody maps is silently private | By design (AC4) | Test each mapper; explain it in the guide |
| Event sourcing changes for users outside this repository | *read*: breaking | Migration note (R19) |
| SQL Server: lost races, a longer transaction | Not run for this document | Existing tests with `Category=SqlServer` |
| CI builds the leftover project `tests/NEvo.Ddd.EventSourcing` by its path | *read*: `.github/workflows/dotnet.yml` | Remove both together, or keep both |

**Cost.** Three new packages with tests and documentation, small changes in Messaging, Messaging.Web and EntityFramework, and one larger change each in event sourcing and
Booking. Moves and renames should be separate Tasks from changes of behaviour.

## Direction questions for owner

For the architecture gate. Each has a recommendation, so "as recommended" is a complete answer.

1. **Who decides when domain events go out?** Recommended: the handler, with the check before the commit (C). If comfort matters more than a visible order, B is the alternative; Booking then
   needs the special cases described above.
2. **Do domain events use NEvo's event pipeline?** Recommended: yes, in a private envelope. The alternative is a small dispatcher of its own: simpler, but a second mechanism.
3. **Three new packages, `NEvo.Ddd`, `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework`?** Recommended: yes.
4. **May event-sourced events stop being public by default?** Recommended: yes. It is a breaking change, but today such an event is public unless somebody marks it.
5. **Typed ids inside the two rich domains, `Guid` everywhere outside?** Recommended: yes. HTTP API and UI then stay as they are.
6. **Are the draft requirements R14 to R19 and the acceptance criteria right?** All four models were compared against them. Recommended: confirm them without change.

## Recommendation

**Model C**, with the decisions above.

**Decision basis**

1. It is the only model that keeps the order of both critical handlers *and* reports a forgotten event.
2. It fits how NEvo works today: explicit save, explicit publish, errors as values.
3. State-based aggregates and event sourcing share the dispatcher and the mapper (R10).
4. It leaves the way to B open. If many applications turn out to call the dispatcher only at the end, that can become an option on the same types.

**The price** is one line in each handler that raises events, and a small hook in the transaction code.

**Rejected:** A, because it changes business behaviour. B, because its rule fails in exactly the handlers where the order matters. D, because an event can be lost silently. Its
strengths live on in event sourcing, which keeps returning events as results.
