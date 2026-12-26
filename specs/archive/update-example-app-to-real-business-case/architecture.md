# Architecture

The design of Model E ([decisions](decisions.md)). New public types of the framework are in the [API draft](api-draft.md); this document only names them.

*Run* means observed in a temporary program, *read* means seen in the source, *inferred* means not tested yet. F, R, AC, D and Q numbers are those of the
[overview](overview.md).

## Chosen structure

### Two setups, the same modules

```mermaid
flowchart LR
    subgraph M[Monolith: one host, one database]
        MR[RoomManagement]
        MA[Availability]
        MV[Reservations]
        MV -- commands and events in one transaction --> MA
        MR -- event in one transaction --> MA
        MV -- query --> MR
    end
    subgraph S[Microservices: one host and one database per module]
        SR[RoomManagement service]
        SA[Availability service]
        SV[Reservations service]
        SV == commands over REST ==> SA
        SV -. events through outbox and inbox .-> SA
        SR -. event through outbox and inbox .-> SA
        SV == query over REST ==> SR
    end
```

### Projects

Everything is in `examples/BookingSystem`.

| Project | Content | May reference |
|---|---|---|
| `NEvo.Booking.<Module>.Domain` | Aggregates and business rules | LanguageExt only |
| `NEvo.Booking.<Module>.Contracts` | Commands, events and queries that **other modules** use, and codes of refusals | `NEvo.Messaging`, `NEvo.Messaging.Cqrs` |
| `NEvo.Booking.<Module>` | Handlers, `DbContext` with migrations, permissions, the user's own commands and queries | Its Domain and Contracts, **Contracts of other modules**, NEvo packages without HTTP |
| `NEvo.Booking.<Module>.Api` | HTTP endpoints of the module | Its module, `NEvo.Messaging.Web` |
| `NEvo.Booking.Hosting` | **What every host needs, split or not:** `AuditDbContext` with its migrations, the named default store, running all migrations one after another before the start, Swagger with sign-in | NEvo packages, `ServiceDefaults` |
| `NEvo.Booking.Monolith` | Host of all modules, embedded IAM | All modules and their Api, `Hosting` |
| `NEvo.Booking.<Module>.Service` | Host of one module | That module, its Api, `Hosting`, `ServiceHosting`, Contracts of the modules it calls |
| `NEvo.Booking.ServiceHosting` | **Everything that only a split needs:** inbox, outbox and their tables, `/dispatch`, calls with client credentials | NEvo packages |
| `NEvo.Booking.Identity.Api` | The moved identity host (Q6) | As today |
| `NEvo.Booking.AppHost`, `NEvo.Booking.ServiceDefaults` | One command starts either setup | As today |

- `<Module>` is `RoomManagement`, `Availability` or `Reservations`.
- The monolith does not reference `ServiceHosting`. A reader sees the cost of a split as one project. What both kinds of hosts need is in `Hosting`, so it does not blur that picture and is not
  written four times. Telemetry, health addresses and the resilience handler stay in `ServiceDefaults`, which other examples use too.
- **`Hosting` does not know the modules.** A host names the contexts whose migrations run and which the audit log tracks.
- The Api projects exist because the endpoint mapping is in a transport package, which the module projects must not reference (AC1). A test checks the references.
- `Documents.Api` moves to `examples/EventSourcing` and references the same `ServiceDefaults`.

### What each module owns

| Module | Data | Commands and queries of users | Used by other modules |
|---|---|---|---|
| RoomManagement | Room: hotel, name, capacity, status | Register, change, deactivate and list rooms | Event `RoomRegistered`, event `RoomDeactivated`, query `GetRoomNames` |
| Availability | Own list of rooms; claims (reservation or maintenance) | Plan, change, complete and cancel maintenance; show free rooms | Commands `HoldRoom`, `ConfirmClaim`, `ReleaseHold` |
| Reservations | Reservation with its period and an optional proposed period | Reserve, change the period, withdraw the change, confirm, cancel, list; list what is overdue | Event `ReservationCancelled`, event `PeriodGivenUp` |

## Package boundaries & dependencies

### Between the modules

| From | To | Through |
|---|---|---|
| Reservations | Availability | Commands of `Availability.Contracts` |
| Reservations | RoomManagement | Query of `RoomManagement.Contracts`, for display only |
| Availability | Reservations | Events of `Reservations.Contracts`: `ReservationCancelled` and `PeriodGivenUp` |
| Availability | RoomManagement | Events of `RoomManagement.Contracts` |

**Accepted trade-off: Reservations and Availability know each other.** Reservations sends commands of Availability, and Availability handles events of Reservations. In the owner's
earlier context map only Reservations depended on Availability. Each new kind of claim would add events that Availability has to know. We accept this because the owner wants
events for what has happened. The walkthrough names it.

It never becomes a circular project reference: **a Contracts project references no other module**. Contracts are referenced only by module projects, by the `.Service` hosts, which
need the types to configure where a message goes, and by the tests. Identifiers in contracts are plain `Guid` values.

### In the framework

No new project, package or reference is needed. The outbox worker is in `NEvo.Messaging.EntityFramework` (Q8), which already gets the hosting abstractions through
`NEvo.EntityFramework`. `NEvo.Messaging` stays free of hosting, HTTP and EF.

## Runtime flow & invariants

### Rules that always hold

1. **Two valid claims on a room never overlap.** A claim is valid when it is firm or its hold has not ended. Every change of claims raises the row version of the room, so of two
   simultaneous writers one fails (run: 15 of 15 rounds). The rule also covers claims of the same reservation: a changed period that shares a day with a period the reservation still
   holds is refused as `room.not-available`. Extending, shortening or shifting a stay by a few days is therefore not possible as a change (D16). This includes the period of an earlier proposal
   whose hold has not ended.
2. **Without a hold there is no reservation.**
3. **Only Availability decides whether a hold is still valid**, with its own clock. Reservations sends a duration, not a point in time. The time that Reservations stores is for display.
4. **Every hold has its own id**, created by Reservations. Confirming, releasing and giving up name that id.
5. **The period that a reservation shows is never given up before a change is stored.**
6. Periods are whole days, and the last day is free (D12).
7. **Two overlapping operations on one object never both succeed on the same old state.** Every aggregate has a version: the room in Availability, the reservation, and the room in RoomManagement. Every change raises
   it. The handler saves **before** it sends or publishes anything, so the loser of a conflict has changed nothing, here or in another module. See "Overlapping operations".

### Messages between modules

| Message | Kind | Effect in Availability |
|---|---|---|
| `HoldRoom` (hold id, reservation, hotel, room, period, duration) | Command | Adds a hold, or refuses: `room.not-available`, `room.unknown`, `room.changed-meanwhile` |
| `ConfirmClaim` (hold id) | Command | Makes the hold firm, or refuses: `hold.expired`, `room.changed-meanwhile`. Firm already: success |
| `ReleaseHold` (hold id) | Command | Deletes a hold that is not firm. Nothing there: success |
| `ReservationCancelled` (reservation) | Event | Deletes all claims of the reservation |
| `PeriodGivenUp` (reservation, hold id) | Event | Deletes that one claim, also a firm one |
| `RoomRegistered`, `RoomDeactivated` (room, hotel) | Event | Adds the room, or accepts no new claims for it. Existing claims stay |
| `GetRoomNames` (room ids) | Query to RoomManagement | None. Without an answer the list shows the rooms without names |

All commands and events can be repeated without harm. Events carry an order key: the reservation id or the room id.

### Operations of Reservations

| Operation | Steps in the handler |
|---|---|
| Reserve | Store as `Pending`; `HoldRoom`; on an error `ReleaseHold`, then return the error |
| Change period | Store the proposed period and its hold id, status and period stay; `HoldRoom`; **only then** publish `PeriodGivenUp` for an earlier proposal; on an error `ReleaseHold` for the new hold, then return the error |
| Withdraw the change | Remove the proposal, status and period stay; publish `PeriodGivenUp` for its hold. Without a proposal: success, nothing happens. A cancelled reservation refuses |
| Confirm | Take over the proposed period if there is one and publish `PeriodGivenUp` for the old one; `ConfirmClaim`; if there is **no usable answer** (`MessageReceiverUnavailableException`), once more with the same message; return the result |
| Cancel | Store as `Cancelled`; publish `ReservationCancelled` |
| List overdue | Reservations and proposals whose time to confirm is over, see below |

Every handler calls `SaveChangesAsync` first and only then sends or publishes, also for cancelling and withdrawing. So an own error or a version conflict is found before anything happens in another module.

**Overlapping operations** (rule 7). A confirmation can take seconds, and its transaction stays open meanwhile. A second operation reads the old state, waits for the row and would then work with a state that is
gone. Run on SQL Server LocalDB: a changed period for days 10-12 is being confirmed slowly, and a second operation comes in. **The result was the same in the monolith and with two hosts:**

| Second operation | Without a version | With a version |
|---|---|---|
| Withdraw the change | Both succeed. The reservation shows 10-12 **without a claim**, and another guest gets the room | Refused; the claim stays firm |
| Change the period again | The same | Refused; the claim stays firm |
| Cancel | Both succeed, correct | Refused; reception repeats it |

SQLite does not show the problem: there the second operation waits before it reads, so both succeed in turn and the result is correct (run). **The test therefore needs SQL Server.**

**Why a new period is held before the earlier proposal is given up:** the event works at once in the monolith, but only after the commit between services. In the other order, a second proposal that shares a
day with the first one was accepted in the monolith and refused by the services. In this order both refuse it (run, both orders in both setups, on SQLite and SQL Server LocalDB). Whoever wants such
days withdraws the change first. Between services the days are free a moment later, as after a cancellation.

**How reception clears the overdue list** (D17):

| Entry | Claim in Availability | What helps |
|---|---|---|
| `Pending` reservation | Ended | Cancel. Confirming is refused as `hold.expired` |
| `Pending` reservation | Firm, because both answers were lost | Confirm again, or cancel |
| Changed period | Ended | Withdraw the change. Confirming is refused as `hold.expired`; the reservation keeps its period |
| Changed period | Firm, because both answers were lost | Confirm again, or withdraw the change: the event deletes a firm claim too (run) |

Reservations cannot see which case it is, because only Availability knows it. Confirming first is always safe.

### Permissions

- **Permissions are checked on the command of the user**, with the scope dimension `hotel` (R16). Each module declares its own permissions; the same dimension id in several modules is
  allowed because the value type is the same (read).
- **Commands between modules carry no permission.** In the monolith no endpoint accepts them. In a service, `/dispatch` as a whole requires a permission that only the other services
  have, for example `availability.call`.

| Run in a temporary program | Result |
|---|---|
| Monolith: reception reserves, the inner command needs nothing | Allowed |
| Monolith: a user without a role | Refused |
| Service: another service sends the inner command to `/dispatch` | Allowed |
| Service: a **user** sends the inner command to `/dispatch` | 403 |
| Service: another service sends a **user's** command to `/dispatch` | 403 |

- The hotel in `HoldRoom` comes from the checked command. Availability refuses a room of another hotel as `room.unknown`, so nobody can reserve a room of another hotel through their own one.
- Roles are composed in the hosts from the permissions of the modules: embedded IAM in the monolith, `claims-roles` or `local-roles` in the services (D13).

### Audit

Handlers that change rooms or maintenance are marked with `[Audited]`. A user calls the module's own endpoint in both setups, so the record names the user in both (AC15).

**The audit log belongs to the host, not to a module.** NEvo allows one log per database, and in the monolith two audited modules share one: with a log per module the host does not
start (run). Each host therefore has an `AuditDbContext` that tracks the contexts of its modules with `TrackChangesIn`. With it, success, failure and a denied attempt were recorded with the
user for both modules (run).

The shared connection needs a **named store** that is also the default store. Without a name every audited handler fails (run); the [audit guide](../../../docs/usage/audit.md) asks for a default store.

### Data

| | Monolith | Each service |
|---|---|---|
| Database | One for all modules | One |
| Module tables | One schema, `DbContext` and migration history per module | The same `DbContext` and migrations |
| Inbox and outbox tables | **None** | One context of the host |
| Audit table | One context of the host | One context of the host, where the module is audited |
| IAM | Its own database | None; the identity host has its own |

All contexts of a host share one connection through `AddEntityFrameworkSharedConnection` and `AddTransactionalDbContext`. Migrations run one after another before the host starts, as
`MigrateIamAsync` does today, because several contexts would otherwise create one database at the same time (inferred).

### The outbox between services

1. Publishing stores **one row per receiver** in the transaction of the business change. Handlers in the same host run in that transaction too (F6, F7).
2. The worker takes only the **first undelivered event of each key and receiver**, for a limited time (lease). So several workers can run, and the order per key stays.
3. It sends the event to `/dispatch` of the receiver. The inbox there ignores a repeated one.
4. The answer decides what happens:

| Answer | Then |
|---|---|
| Success | The row is marked as published |
| The receiver is not reached (connection, login, wrong address, proxy) | The event waits with growing pauses, without a limit of attempts. After three different events in a row the whole receiver is paused |
| The receiver says that it cannot work now, or gives no result in time | The event waits in the same way, but the receiver is not paused |
| The receiver does not accept the event (for example too large) or could not handle it | Counts as an attempt. After the last one the row is set aside with its error, and later events with the same key wait for an operator |

**One bad event does not stop the others.** A failure delays only its own key, and rows that were delayed least come first. An operator can see, retry or discard every undelivered event, also
one that still waits. The [API draft](api-draft.md#how-the-caller-reads-an-answer) has the exact rules and the run: 40 of 40 healthy events passed six bad ones; with the former rule it was none.

**Several handlers in the receiver:** it says "cannot work now" only if every error is temporary. Otherwise the attempt counts.

**Run on SQLite and SQL Server LocalDB:** four workers, one stopped with rows in its hands, two receivers, eight keys and random unreachable answers. 92 of 96 events arrived without a
duplicate and in order. The other four were the event that cannot be handled and the three behind it.

**What the order does not promise.** It follows the moment of publishing. For one key this is right as long as changes of the same object exclude each other, for example through a row
version. Two instances of a service whose clocks differ by more than the time between two changes can swap them. If the clocks differ by more than the lease (30 seconds), one worker takes rows that another still
sends: delivery stays "at least once", but the order of a key can be lost. Every handler of the example gives the same result then.

## Failure & transaction semantics

| Situation | Monolith | Microservices |
|---|---|---|
| Availability refuses | Everything rolled back; 409 with the code | Reservation rolled back; the same 409 with the same code |
| Error after the hold | Everything rolled back | The handler releases the hold; otherwise it ends after 15 minutes |
| Crash after the hold | Everything rolled back | The hold ends after 15 minutes |
| Availability is down | Cannot happen | Reserving, changing and confirming fail with 500 and store nothing. Cancelling and withdrawing a change work, the room is freed later |
| The identity host is slow or down | Users cannot sign in; nothing else changes | Nothing changes for others while a service still has a token, up to 30 minutes. After that, or after a restart of the service, it gets none. Reserving, changing and confirming then fail with 500, after at most 2 seconds per message, and store nothing. Cancelling and withdrawing work for users who are signed in. Lists show rooms without names. Events wait and are not counted |
| One answer to a confirmation lost | Cannot happen | The second try succeeds |
| Database or outbox table of a service missing or down | The host does not start, or requests fail | The worker logs the error, pauses and goes on. The host keeps running, and events arrive later |
| Both lost, or a crash while confirming | Cannot happen, or everything rolled back | A firm claim that Reservations does not know. Reception finds it in the overdue list (R15) |

- **A refusal is a value, a failure is anything else.** Modules return `MessageRefusedException` with a stable code. The handler of Reservations asks a second time only
  when there is no usable answer (`MessageReceiverUnavailableException`), which never happens in the monolith. Every other error is returned at once.
- **One place translates refusals.** The Domain returns its own `Refusal` with a code, and the module turns it into `MessageRefusedException` with the same code and message. The Domain is the source of the
  codes. The Contracts project repeats, as constants, only those that another module can receive (`room.not-available`, `room.unknown`, `hold.expired`, `room.changed-meanwhile`), because it may not reference the Domain.
  A test compares both, so a changed text cannot go unnoticed.
- **A refusal always rolls back the shared transaction** in the monolith ([failure semantics](../../../docs/development/failure-semantics.md)). So a handler never asks "is it
  free?" with a command and continues after a no. It returns the refusal.
- **A version conflict in a user's operation is a refusal, not a 500.** Nothing is stored, and the user looks again and repeats.

  | Where | Code |
  |---|---|
  | Holding a room, `ConfirmClaim`, every operation on maintenance, changing a room in RoomManagement | `room.changed-meanwhile` |
  | Every operation on a reservation | `reservation.changed-meanwhile` |
  | Publishing an event whose handler in the same host meets a conflict: deactivating a room / cancelling, withdrawing, changing or confirming a reservation | `room.changed-meanwhile` / `reservation.changed-meanwhile` |

  **A version conflict of an event is a refusal for the user too.** The handler of the event does not change: it returns the conflict as an error, so between services the event counts an attempt and is sent again. The module that
  **publishes** turns this error into its own `...changed-meanwhile`, but only when every error of the event is a version conflict. This can happen only in the monolith, where everything is rolled back and the
  second try succeeds. Between services the operation succeeds at once. Before, the monolith answered 500 with the text of EF Core (run: deactivating a room while somebody holds it).
- **Losing a race is a refusal.** The handler of `HoldRoom` saves by itself and turns a version conflict of the room into `room.changed-meanwhile`. Without this the loser gets a technical
  error on SQL Server; with it, every loser in 15 rounds got a refusal, in both setups and on both databases (run, with the code `room.not-available` at that time).
  The version belongs to the whole room, so two guests who reserve the same room for **different** days at the same moment can conflict too. `room.not-available` would be wrong for the loser, whose days are free:
  `room.changed-meanwhile` says that it is worth trying again. A loser that reads the room only after the winner has finished gets `room.not-available` when the days overlap. Tests of a race accept both codes.
- **Time limit.** The caller keeps its transaction open during the call, so the client for Availability gets a total limit of 5 seconds, including the repetitions that
  `ServiceDefaults` adds. These repetitions send the same message id, which the inbox ignores. The limit is `HttpClient.Timeout` of that named client, set in the host with
  `services.AddHttpClient("availability", c => c.Timeout = TimeSpan.FromSeconds(5))`. This works because `ServiceDefaults` adds the resilience handler with `ConfigureHttpClientDefaults`. A handler added
  to the client itself would silently replace the limit with none (run), so the test of the limit measures the real duration.
- **The token has a limit of its own: 2 seconds.** `OAuthAuthenticationStrategy` gets the token with a client of its own, so the 5 seconds above do not cover it. It keeps the token until shortly before it expires; the identity host allows only 60 token requests a minute from one address, and one before every message used them up (run). The host sets
  `HttpClient.Timeout` of the token client in the same way. One try then takes at most 7 seconds, and a confirmation with its second try at most 14, below the 30 seconds that a waiting SQL command has by
  default.

  | Run with the resilience handler as `ServiceDefaults` adds it | Without a limit | With 2 seconds |
  |---|---|---|
  | Identity host is slow | 30.0 s | 2.0 s |
  | Identity host is down | 14.1 s | 2.0 s |
- **Cancellation.** A cancelled request returns `Left(OperationCanceledException)` and rolls back. The cleanup with `ReleaseHold` does not use the cancelled token, but a short one of its own.
  Getting a token cannot be cancelled, because `IAuthenticationStrategy` takes no `CancellationToken`. Its limit of 2 seconds ends it.
- **Isolation.** No transaction spans two hosts.

## Documentation & verification impact

### Documentation

| Document | Change |
|---|---|
| `guides.example-app-walkthrough` | Rewritten: one scenario in the monolith, the same one split, then the failure table above |
| `guides.cross-service-messaging` | Command or event; refusals; queries; the outbox worker; cleaning up after a failed call |
| `guides.inbox-outbox`, `development.inbox-outbox` | Delivery, lease, order and its limits, events that wait or were set aside, the migration, **the corrected block for the SQL Server layout** |
| `development.failure-semantics` | Answers of the receiver, also for several handlers, partition assignment |
| `guides.commands`, `guides.queries`, `guides.troubleshooting` | 409 and refusals, queries over REST |
| `guides.audit` | One log for several modules in one database; what really happens without a default store |
| References of `NEvo.Messaging`, `.Cqrs`, `.Web`, `.EntityFramework` and `NEvo.Web` | New types. The reference of `.Cqrs` no longer says that queries never leave the host |
| `project.known-issues` | Outbox entry and discarded response body removed; `AggregateEvolver` entry removed; `PersistentStepExecutor` added |
| `development.testing-strategy`, `local-setup`, `package-boundaries`, `architecture-overview`, `coding-conventions`, `event-sourcing`, `README.md`, usage guides that name the old example | New paths and names; generated index |

### Verification

| What | How | Criteria |
|---|---|---|
| Rules of the domain | Unit tests of the Domain projects | AC2 |
| Codes of refusals | Every code in `Contracts` exists in the Domain, and every code that the three commands can refuse with exists in `Contracts` | AC6 |
| Changed periods | Shares a day with the period, or with an earlier proposal: refused in both setups. Withdrawn: the days are free, status and period stay | AC16 |
| Same results in both setups | One set of scenario tests, run against the monolith and against three hosts on real ports. A step that waits for an event polls for a short time in both | AC1, AC11, AC16 |
| Failures | Separate tests per setup: stopped service, lost answer, crash after the hold | AC12, AC13, AC17 |
| Simultaneous reservations | SQL Server, both setups | AC10 |
| Overlapping operations on one reservation | **SQL Server**, both setups: a slow confirmation, and meanwhile withdraw, change or cancel. The second gets 409 with `reservation.changed-meanwhile`, and the confirmed period keeps its claim | AC16 |
| Identity host is slow or down | **With a token:** everything works. **Without one:** operations that ask another module fail within the limits and store nothing; events wait without a counted attempt and arrive later | AC12 |
| Number of token requests | More than 60 messages in a minute with the default limit of the identity host: all succeed | AC12 |
| An event loses a race in the monolith | SQL Server: a user's operation gets 409 with the code of the publishing module, nothing is stored, and the second try succeeds | AC6, AC10 |
| Database of the receiver offline, locked or in a deadlock | With the rules of the application the event waits and no attempt is counted | AC3 |
| Roles, scopes, audit | The scenarios of today's `NEvo.ExampleApp.Tests`, in the three modes | AC7, AC14, AC15 |
| Outbox, migration, lease, F6, refusals, queries | Tests of the framework packages, on SQLite and SQL Server | AC3 to AC6, AC18 |
| Bad events | For each group of answers one bad event and healthy ones with other keys; several bad ones at once; a receiver that is really down | AC3 |
| Errors of events at `/dispatch` | Single, several, isolated and thrown errors, with and without a transaction provider | AC3 |
| Migration with the clustered layout | SQL Server: the table equals the model, one event for two receivers | AC3 |
| References of the module projects | A test that reads the project files | AC1 |

The tests move to `tests/NEvo.Booking.Tests` and, for `Documents.Api`, `tests/NEvo.EventSourcingExample.Tests`. `NEvo.Booking.Tests` gets the tests with `Category=SqlServer`; the
container in CI exists already.

### Not tested yet

Three separate hosts at once, version conflicts of `ConfirmClaim`, of maintenance and in RoomManagement, the time limit together with the repetitions of `ServiceDefaults`, migrations of several contexts in one database, a
receiver whose database is down, separate loops for several receivers, and clocks that differ. The worker went on after a missing table on SQL Server (run); a database that goes down later was not tried.
