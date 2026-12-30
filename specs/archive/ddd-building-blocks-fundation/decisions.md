# Decisions

This document says **what** was decided and **who** decided it. If another document of this Specification says something else, this one is right.

## Context

NEvo has building blocks for event-sourced aggregates only. State-based models, as in the Booking System, write the same plumbing by hand, and each command handler decides itself which event to publish. The
[overview](overview.md) has the requirements, the [solution options](solution-options.md) the comparison.

Two handlers of Booking made the choice: `ChangeReservationPeriod` needs its events *after* the call to another module, `ConfirmReservation` needs them *before*. One automatic moment cannot serve both.

## Options considered

| Model | When domain events go out | Result |
|---|---|---|
| A | With every `SaveChanges` | Rejected: changes business behaviour in Booking |
| B | At the end of the command handler | Rejected: wrong in exactly the two handlers above |
| B+C | Where the handler says; the rest automatically at its end | Rejected: a forgotten call sends events at the wrong moment, and nobody notices |
| **C** | **Where the handler says. The transaction refuses to commit while an event is left** | **Approved** |
| D | The aggregate returns its events | Rejected for state-based models: an unused result is lost silently. Event sourcing keeps this style |

## Approved decision & basis

**Model C.** The owner chose it in the review of 2026-12-30 and confirmed it at the architecture gate on the same day, without further remarks.

### Decided by the owner

| Id | Decision | Where |
|---|---|---|
| D1 | The aggregate collects its events, the handler dispatches them, a check before the commit finds forgotten ones | Review |
| D2 | Three new packages: `NEvo.Ddd`, `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework` | Review |
| D3 | A domain event is a plain type. NEvo's existing pipeline carries it in an envelope that never becomes a public contract of Messaging | Review |
| D4 | A domain event is private to its **bounded context**, not only to the process. Kept by project references, the internal envelope and tests, without infrastructure that isolates modules | Review |
| D5 | A failure while domain events are handled cannot be ignored: the transaction does not commit | Review |
| D6 | An integration event is made by a mapper that sees all events of one dispatch. The guide documents what splitting a dispatch does | Review |
| D7 | Event-sourced events become private by default and share the mapper. This is an accepted breaking change | Review |
| D8 | Typed ids wherever they improve the model, `HotelId` included. Authorization and persistence do not dictate the type. Public contracts and the HTTP API of Booking stay | Review |
| D9 | No base class and no marker interface for domain services, policies, factories and specifications. The guide shows them with examples | Review |
| D10 | `NEvo.Transactions` gets a public, general interface for validators that run before a commit | Gate, question 1 |
| D11 | `NEvo.Messaging` gets the internal in-process message. `/dispatch` refuses only this one (narrow rule) | Gate, question 2 |
| D12 | Event-sourced events become plain types without `Id` and `CreatedAt`. An old one stops the build or the start | Gate, question 3 |
| D13 | Dispatching without a transaction, or a host without the check, is an error unless the host allows it on purpose. **This holds only for aggregates that collect their events** (see D17) | Gate, question 4 |
| D14 | `[DomainEvent]` is removed, `IProjectable<TId>` becomes `IEntity<TId>`, `Refusal` becomes a type of the framework | Gate, question 5 |
| D15 | R14 to R24 and AC1 to AC17 are confirmed | Gate, question 6 |

### Worked out in the design

These follow from the decisions above and from the findings of the reviews. D16 to D26 were approved with the API; D27 to D29 and the clarification of D21 were confirmed by the owner during breakdown to settle F17–F20. D30 to D34 answer the owner's request of 2026-12-30 for more readable code, and the answers they gave in the review and after it. In their next review the owner approved the result in principle and asked for refinements: D35 to D38 are new, and D28, D30, D31, D33 and D34 changed.

| Id | Decision | Reason |
|---|---|---|
| D16 | A domain event **always joins the transaction of its command**, whatever the host set as default for events. A handler with its own transaction (`RequiresNew`, `Suppress`), by attribute or by `ForHandler`, stops the start | F13. With the host default `Suppress`, handlers ran outside the transaction (*run* by the reviewer) |
| D17 | `AddDomainEvents()` switches on the rules of D13. `AddEventSourcing()` uses the same dispatcher without them | F11. The Documents example has no transactions |
| D18 | `NEvo.Messaging.Ddd` recognizes a check by an internal marker interface in `NEvo.Ddd`. The EF Core check registers it itself, a check of the application gets it with D37 | F11. The two packages do not know each other |
| D19 | The notes of the check belong to one transaction and end with it. **After a rollback the waiting events are discarded** | F12. Their change was rolled back too, so they never happened. Otherwise a later operation in the same scope reports or publishes them |
| D20 | `ITransactionValidator` therefore has a second method, `Abandon`, with an empty default | D19 |
| D21 | A handler that dispatches the aggregate that is being dispatched **while its domain events are being handled** joins the running dispatch; its call returns success at once. Once the mapper finishes and integration events are published, the running dispatch for that aggregate ends, so a dispatch triggered during in-process integration event publishing starts a new group of its own | F15, F17. The mapper sees one group for domain events; once published, in-process integration handlers behave like separate services and do not lose events |
| D22 | An event that derives from `Event` is refused in three places: at start for every aggregate registered with `AddEventSourcing`, by the executor before it stores anything, and by the dispatcher | F14. Discovery alone runs late and does not cover handwritten handlers |
| D23 | A handler for an abstract event or an interface stops the start | NEvo finds handlers by the exact type, so it would never run |
| D24 | `NEvo.Ddd` references nothing, not even LanguageExt | No type needs it |
| D25 | The dispatcher has a second method that takes the events directly | Event sourcing returns events and does not collect them |
| D26 | A typed id overrides `ToString()` in one line. The contract cannot do that for a struct; it covers `IFormattable`, which audit, order keys and interpolation use | Otherwise `"text" + id` shows `HotelId { Value = … }` |
| D27 | `IDomainEventDispatcher` unwraps errors only from domain event handlers; errors from `IEventPublisher` pass through unchanged (still marking the transaction for rollback) | F18. Keeps a downstream module's failure distinct from a refusal of the command itself (R6) |
| D28 | The mapping methods require `where TAggregate : class` and refuse at registration any interface or class that implements neither `IDomainEventSource` nor `IAggregateRoot<TId>`, and a domain event that is abstract or an interface | F19. Prevents registrations that silently never match |
| D29 | `DomainEventConfigurationException` lives in `NEvo.Ddd` so both `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework` throw the same exception type for configuration errors | F20. Zero new dependencies; consistent public exception type across both packages |
| D30 | **Readability is an engineering principle, not a syntax rule.** A business decision should be visible in the code; statements, early returns and good names usually do that better than nested expressions. The [principles](code-readability.md#the-principles) go into `docs/development/coding-conventions.md`. Nobody counts lambdas: code may depart from a principle when it reads better that way | Owner request, softened in the review. Today's guideline prefers composition and does not say when to stop |
| D31 | The code written so far is changed by these principles **without a change of behaviour or public API**. The existing tests prove it and are not edited. The [list](code-readability.md#all-changes) is complete: what is not on it stays. The mapping API and the refinements around it (D32 to D38) are separate: they change the six [named tests](code-readability.md#tests-that-change) | Owner request. A cleanup that needs a changed test is no cleanup |
| D32 | **One domain event in, one integration event out is the basis.** In the examples every domain event is announced, unless there is a business reason to leave it out or to join it, and a comment says the reason. An event is never dropped because another one is in the group. `Cancel()` therefore raises only `Cancelled`; other modules hear the same as today. One exception in the shop example: `ChangedOrderMapper` leaves `OrderWasChanged` out for a cancelled order, because it tells the warehouse what to pack, and nobody packs a cancelled order | Owner, 2026-12-30. The mapper that joined `HoldGivenUp` and `Cancelled` did not state its reason and threw events away. The owner confirmed the exception in the review of the breakdown (attempt 5) |
| D33 | The simple case costs one line that reads "from, to": `AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>(e => new(…))`. No class, no reflection. `AddIntegrationEventMapper<TAggregate, TMapper>` registers a class for everything else, with examples in `samples`: a header with its lines, a summary | Owner: "easy to use, but flexible". The name says that a mapping rule is registered, not an event. The third type makes the rule complete, so a duplicate can be recognized (D36) |
| D34 | **What leaves the domain is a domain decision and stands in its slice.** Mappings and mappers can be added from several places, any number for one aggregate, each independent of the others. The module registers itself as a whole with one call of the host. This replaces "one mapper per aggregate" | Owner: a domain must register completely, and own aggregators of events must stay possible |
| D35 | **One domain event can have any number of mappings**, one per type of integration event. A mapping gets the event alone, or the aggregate and the event. The second form is only for aggregates that collect their events: for others it does not compile. It sees the aggregate as it is after the handlers of its domain events, not as it was when the event was raised | Owner: several integration events without forcing the logic into one class. With the aggregate, an event does not have to carry data only so that somebody can map it. The executor of event sourcing has no new state of the aggregate, only its events |
| D36 | **Mappings add up along the inheritance of the aggregate.** What is registered for a base class applies to every derived class, and a derived class only adds. **With event sourcing, a class derived from the aggregate is one of its states** (`ApprovedDocument` of `Document`), and events are dispatched for the aggregate that the command names. A mapping or mapper for a state would never run, so the host does not start; the error names the aggregate to register it for. The order is fixed: mappings in the order the events were raised, for each event those of the base class first, then by registration; after them the mappers, base class first, then by registration. Refused is only what would publish the same thing twice: the same aggregate, domain event and integration event, or the same mapper, also when one registration is for the base class and one for the derived class | Owner: a registration for a derived aggregate must not silently disable the inherited ones. This replaces "the nearest class that has a registration is used alone". States (F37): the loaded object cannot decide, because at creation there is none, and an event can change the state |
| D37 | An application that stores aggregates without EF Core registers its own check: `AddCustomDomainEventCheck<TValidator>()`. The check is an ordinary `ITransactionValidator`, and the host then starts without `AddDomainEventCheck<TDbContext>()`. It covers only its own store: every transactional `DbContext` that stores aggregates still needs `AddDomainEventCheck`, which startup validation now enforces even alongside a custom check (D40). `UndispatchedDomainEventsException` lives in `NEvo.Ddd`, so every check reports the same error | Owner: a public extension point for other ways to store. Until now such a host could only switch the rule off. No new type: the interface of D10 is enough |
| D38 | **A validator only validates.** It reads and answers, changes no data, sends nothing and calls no other system. An error rolls back the **local** transaction. `Abandon` forgets what the validator noted about it. Neither undoes what another system did: that is **compensation**, needs a message or a process of its own, and is not part of this work | Owner. Work a validator adds is neither checked nor taken back |
| D39 | **Aggregate-aware batch mappers** (`IAggregateIntegrationEventMapper<in TAggregate>`, `AddAggregateIntegrationEventMapper<TAggregate, TMapper>()`, `where TAggregate : class, IDomainEventSource`) stand alongside `IIntegrationEventMapper<TAggregate>` with the same additive inheritance, deterministic ordering (after single-event mappings, ordered by base-class depth then registration order), duplicate detection, null refusal, and rollback handling | Owner, final DDD review (`51cc79bd`). Consistent with aggregate-aware single-event mappings (D35) |
| D40 | **Unchecked EF Core `DbContext`s are caught at start even when `AddCustomDomainEventCheck<TValidator>()` is registered.** Closed through a minimal internal store-type seam in `NEvo.Transactions` (zero new public API, no DDD/EF knowledge in `NEvo.Transactions`, implemented by `NEvo.EntityFramework`, consumed by `NEvo.Messaging.Ddd`) and a checked-store marker in `NEvo.Ddd` | Owner, final DDD review (`51cc79bd`). Closes the configuration gap without breaking package boundaries or adding general-purpose persistence metadata APIs |
| D41 | **`samples/` and `examples/` are consolidated under `examples/`.** Existing application examples (`BookingSystem`, `EventSourcing`, `IamConsole`) remain the primary references; non-redundant independent concept examples live in `examples/Concepts/NEvo.Examples.Concepts` with `tests/NEvo.Examples.Concepts.Tests`, and integration event contracts in examples never reference domain types | Owner, final DDD review (`51cc79bd`). Single demonstration hierarchy, no parallel `samples/` collection |

## Accepted trade-offs & deferred decisions

**Accepted**

| Trade-off | Why it is acceptable |
|---|---|
| One more line in each handler that raises events (eight in Booking) | It shows the moment, and a forgotten line is an error |
| The EF Core check sees only aggregates that a `DbContext` in a NEvo transaction tracks or has saved | The guide names what it cannot see. For other ways to store there is D37 |
| A derived aggregate cannot switch off a mapping of its base class | Switching off silently is what D36 prevents. Who needs a difference registers the mapping for the derived classes and not for the base class |
| Several integration events of the **same** type from one domain event need a mapper | A second mapping of the same three types is almost always a mistake, and a small mapper class says what is meant |
| What a mapper announces comes after what the mappings announce, also when it belongs to an earlier domain event | A mapper sees the whole dispatch, so it has no place among the events. When the order matters to a receiver, one mapper announces both |
| `NEvo.Messaging` knows one internal concept for DDD | The alternative is a second event pipeline |
| Nobody is warned when a domain event has no mapping | Private is the intended default |
| Event sourcing: events in a store outside the transaction stay stored when a handler fails | As today. A durable store is a non-goal |
| Attributes such as `[RequirePermission]` have no effect on a domain event | The permission belongs to the command |

**Deferred**

| Topic | State |
|---|---|
| Automatic dispatch at the end of a handler (B+C) | Can be added later on the same types |
| Building block for the Specification pattern | Not now. The guide explains the pattern |
| Handlers in memory after the commit | Not planned: an integration event does this reliably |
| `/dispatch` accepts messages marked `[PrivateMessage]` | Out of code scope (D11, R1); documented in `docs/project/known-issues.md` by this Specification |
| Leftover project `tests/NEvo.Ddd.EventSourcing` and its CI steps | Deferred outside this Specification (CI kept untouched per owner decision) |

## Consequences

- **Applications without DDD:** no change, no new assembly.
- **Applications with event sourcing:** a one-time migration of events and their handlers. Receivers in other hosts hear nothing until there is a mapping; this is the only step that no error reports.
- **Booking:** Availability and Reservations use the packages, RoomManagement does not. Business behaviour, contracts, HTTP API, schema and both deployment models stay.
- **Public API:** 15 new types and their registration methods in three packages (with `AddIntegrationEventMapping`, D33, `AddAggregateIntegrationEventMapper`, D39, and `AddCustomDomainEventCheck`, D37), one new interface in `NEvo.Transactions`, two removed types, one moved. All are in the [API draft](api-draft.md).
- **Work order and tests** are in the [architecture](architecture.md#documentation--verification-impact).
