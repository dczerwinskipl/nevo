# Solution options

**Decision needed:** when a module needs another module, does it use a command, an event, or a message through the outbox (Q1 and Q2 of the
[overview](overview.md))?

**Recommendation:** Model E. The owner agreed on 2026-12-25. [Decisions](decisions.md) lists all answers; the architecture gate approved the model.

- **A question that needs an answer is a direct command.** "Hold this room" runs in the same transaction in the monolith, and over REST between services.
  No hold means no reservation.
- **Something that has happened is an event.** "Reservation cancelled" is handled in the same transaction in the monolith, and goes through outbox and
  inbox between services.
- **What a split breaks is repaired simply:** a `try/catch` that releases the hold, and a maximum time after which an unconfirmed hold no longer counts.

The business logic is the same in both kinds of hosts, the behaviour in a failure is not. That difference is a lesson of the example: start with the simple
monolith, because it does not have these problems.

In this document, *run* means observed in a temporary program on SQLite and on SQL Server LocalDB; *read* means seen in the source or
documentation; *inferred* means a conclusion that nothing has tested yet. F, R, AC, C, D and Q numbers are those of the overview.

## Existing solutions & framework constraints

| Need | Already in NEvo | Missing |
|---|---|---|
| Call a module here or in another host with the same code | `ICommandDispatcher`; `AddRestMessageDispatcher` switches a command to REST by registration | The caller cannot tell a refusal from a failure (F11) |
| One transaction for several modules | A command joins the transaction of its caller; `AddTransactionalDbContext` for one `DbContext` per module | Nothing |
| Handle an event in the same transaction | `IEventPublisher` without `AddOutbox()` | Nothing |
| Save an event with the business change | `AddOutbox()`, `EntityFrameworkMessageOutbox` | A worker that delivers it (F1, F8); a decision per receiver (F6, F7) |
| Ignore a repeated event | `AddInbox()` | Nothing |
| Keep events about one thing in order | `PartitionKey` in the envelope and the outbox row; `PartitionKeyAttribute`, `PartitionKeyTypeAttribute`, `IPartitionProvider` | Nothing uses them. The [API draft](api-draft.md) uses `PartitionKeyAttribute` |
| Ask another host a query | The REST strategy implements `DispatchAsync<TResult>` | `QueryDispatcher` never uses it (F9); the endpoint cannot answer (F10) |

**.NET** has what a worker needs (`BackgroundService`, `PeriodicTimer`, `TimeProvider`). **NuGet:** no referenced package delivers messages. MassTransit, Wolverine,
NServiceBus and CAP bring their own handler pipeline, which would replace the part of NEvo that the example shows, and C3 requires approval.

**Fixed by the repository:** no transaction spans two connections ([transaction model](../../../docs/development/transaction-model.md)). A joined command that
returns `Left` always rolls back the shared transaction ([failure semantics](../../../docs/development/failure-semantics.md)). Another host sees the
calling service, not the user ([ADR-0002](../../../docs/decisions/ADR-0002-authorization-model.md)).

## Candidate models

The example in all of them: Reservations wants a room, Availability decides. The letters continue those of the earlier versions of this document.

| Model | "Hold this room" | "Reservation cancelled" | While waiting for Availability |
|---|---|---|---|
| **E: direct command, events through the outbox** | Monolith: same transaction. Split: REST, the caller waits | Monolith: same transaction. Split: outbox | There is no waiting: held or refused |
| **C: everything between hosts through the outbox** | Monolith: same transaction. Split: outbox, the answer comes as an event | As E | The reservation is `Pending` |
| **A: outbox in the monolith as well** | Outbox | Outbox | The reservation is `Pending` |
| **B: direct command, always its own transaction** | Commits separately, also in the monolith | Outbox | There is no waiting |

A and C were recommended in earlier versions. They assumed that both hosts must behave the same in a failure, and that a reservation made while Availability is
down is finished later. The owner wants neither.

### Model E in detail

```mermaid
sequenceDiagram
    actor U as Reception
    participant R as Reservations
    participant A as Availability
    U->>R: Reserve room
    R->>A: HoldRoom, until ... (command)
    alt free
        A-->>R: Held
        R-->>U: Pending
    else taken, or Availability cannot be reached
        A-->>R: Refused, or no answer
        R-->>U: Error, no reservation
    end
    U->>R: Confirm
    R->>A: ConfirmClaim (command)
    A-->>R: Firm, or refused because the time is over
    R-->>U: Confirmed, or error
    U->>R: Cancel
    R-)A: ReservationCancelled (event)
```

`Pending` has the meaning of the owner's earlier project: the reservation waits for the **confirmation by reception**, not for Availability. The hold behind it has a
maximum time. That one rule also cleans up holds whose reservation was never stored. Nothing has to run for it: Availability simply ignores expired
holds when it looks for a free room.

**Every hold has its own id.** Reservations creates it, and `ConfirmClaim` and `ReleaseHold` name it. A new hold never removes another one, so releasing a refused or failed
change cannot touch the original hold.

**A changed period is a proposal** (D9), for a `Pending` and for a `Confirmed` reservation. It gets its own hold, and the reservation keeps its status and period. Confirming takes
the new period. The old one is given up by an event, `PeriodGivenUp`, which is stored together with the confirmed change. So a failure or a lost answer cannot give
away the period that the reservation still shows. A second proposal gives up the first one in the same way, after its own hold was accepted. The new
period must have no day in common with one the reservation still holds (D16), and reception can withdraw the change (D17).

**A lost answer to `ConfirmClaim`** looks like a failure to Reservations, but Availability has already made the claim firm. The handler asks once more, which is safe. If that
answer is lost too, the claim stays firm and does not end by itself. What limits the damage: the reservation's own period is never lost, reception gets a list of
reservations and changes whose time to confirm is over, and confirming again completes the case even then. Cancelling frees all claims.

Usage sketch, **not binding**. Only NEvo types that exist today, no new call in the module:

```csharp
var hold = Guid.NewGuid();
reservations.Add(reservation);                                             // keeps the hold id
await db.SaveChangesAsync(ct);                                             // own errors first, the other module last
var held = await commands.DispatchAsync(new HoldRoom(hold, id, room, period, until), ct);
if (held.IsLeft) { await commands.DispatchAsync(new ReleaseHold(hold), ct); }   // the "catch": best effort
return held;

// Host with Availability inside: nothing to register. Host without it:
services.AddRestMessageDispatcher(o => { /* name, address */ }, typeof(HoldRoom), typeof(ConfirmClaim), typeof(ReleaseHold));
```

### What happened in the test

The same module code ran in one host and in two, on both databases, with the same outcomes.

| Situation | Monolith | Two hosts | What helps after the split |
|---|---|---|---|
| Free room, then confirmed | Held, then firm | The same | |
| Room taken | Refused, no reservation | The same | Refusals readable over REST (R8) |
| Two guests at once, 15 rounds | Exactly one reservation in every round | The same | Row version of the room, in both |
| Cancelled | Room free at once, **no outbox used** | Room free when the event arrives; delivered twice it did no harm | Outbox and inbox |
| Error after the hold | Everything rolled back | Hold released | **`try/catch`** |
| Crash after the hold | Everything rolled back; the next guest gets the room | **The room stays blocked**, then free again after the maximum time | **Maximum time** |
| Change to a taken period | Refused, the original period can be confirmed | The same | Hold id |
| Change not confirmed in time | Still `Confirmed` with the old period; the proposed days are free | The same | |
| Crash while the period is changed | Everything rolled back | Original claim unchanged; the new hold expires | **Maximum time**, hold id |
| Crash after confirming | Everything rolled back, still held | Claim firm, reservation still `Pending`; confirming again repaired it | Confirming can be repeated |
| One answer to a confirmation is lost | Cannot happen | Confirmed | One more try |
| Both answers are lost | Cannot happen | **Claim still firm one hour later**, reservation `Pending`; confirming again repaired it | Reception; later a saga |
| Both answers are lost for a change | Cannot happen | **Both periods firm**, reservation `Confirmed` with the old one; confirming again repaired it | Event for the old period |
| Answer to a new hold is lost | Cannot happen | No reservation, hold released | `try/catch`, otherwise maximum time |
| Availability is stopped | Cannot happen | New reservation: error. Cancelling works, and the room is freed after the restart | Outbox |
| Confirmed too late | Refused | The same | |

**This table is the core of the walkthrough.** Its second column has no special handling at all; every entry in the last column is work that only the split causes.

## Acceptance criteria coverage

Only the criteria that separate the models. The others need the same work in each.

| Criterion | E | C | A | B |
|---|---|---|---|---|
| AC1 Same scenario tests against both hosts | Yes, for results and refusals | Yes, after waiting for the answer | Yes | Yes |
| No hold, no reservation (owner) | **Yes** | No: a `Pending` reservation exists before the answer | No | Yes |
| Monolith rolls everything back (owner) | **Yes** | Yes | No | **No** |
| AC3 Reliable outbox | Used for events between hosts | Used for all messages between hosts | Used everywhere | Used for events |
| AC8 The walkthrough shows what changed in the hosts | Yes, and which problems a split adds | Yes | Only that nothing changes | Partly |
| AC10 One of two simultaneous reservations | Yes (run) | Not run | Not run | Not run |

AC12 as drafted (finish a reservation later that was made while Availability was down) contradicts the owner's direction. The overview now asks for the opposite.

## Differentiating trade-offs (cost, quality, coupling, DX)

| Dimension | E | C | A | B |
|---|---|---|---|---|
| Module code | Calls that exist today | A new way to send commands, late answers, an extra state | As C | Calls that exist today, in separate steps |
| Framework work beyond R6 to R8 | **None** | Commands through the outbox; endpoints that wait for the answer | As C, plus an identity for the worker | None |
| Infrastructure in the monolith | **None** | None | Outbox, inbox, worker | Outbox for events |
| Availability is down | **No new reservations** | Accepted and finished later | Accepted and finished later | No new reservations |
| Leftovers after a failure | Only when split; end after the maximum time, except a claim confirmed without Reservations knowing it | Failed messages for an operator | Failed messages for an operator | In the monolith too |
| Message order problems | Only between events | Also between a claim and its release | Also inside the monolith | Only between events |
| What a reader learns | When to use a command or an event, and what a split costs | How to work without immediate answers | How to hide the difference | How to separate transactions |

### Choices for the outbox between hosts

The outbox carries events only. These rules come from the earlier versions and stay valid for events.

**1. Not every failure counts as a failed attempt.** If the other host cannot be reached or cannot work now, the event waits, with growing pauses and without a limit, but events with other keys
go on. Only an event that the receiver does not accept or cannot handle counts attempts and is then set aside with its error, visible to an operator. In the program a stopped host was tried
eight times and the event arrived after the restart; the limit for real errors was three (run). Over REST the worker needs to see the kind of failure (F11).

**2. After a failure, later events with the same key for the same receiving module wait.** Others go on. Without the key an old event can overtake a newer one; without the
receiver, one module can block another (both run, with commands). Example: "room deactivated" must not arrive before "room registered".

**3. An event can have several receivers, in the same host and in others (F6, F7).** Local ones handle it in the transaction, each remote one gets its own row. A host that
forgets a receiver would drop the event silently (run), so it should fail for an event with neither a local handler nor a target. **This rule applies only when the new delivery is
registered.** An application with `AddOutbox()` and its own publisher keeps today's behaviour: one row per event, without a receiver, and nothing fails. With only the two extreme setups (D10) the
example itself does not mix local and remote receivers, so a test of the framework covers F6 (D14).

**4. Today's `OutboxMessages` table is repaired** (owner, 2026-12-25). There is one outbox table and none of F1 to F5 stays a known issue. The price is an exception to C2: **every
application with an outbox needs a migration**. The alternative was a second table for delivery next to the old one, without a migration for others, but with two formats and two
known defects.

| Finding | Repair in the table |
|---|---|
| F1 Nothing marks an event as sent | Use the existing `Status`. How the outbox contract grows without needlessly breaking other implementations is decided in the API draft |
| F2 Order is lost; F5 storing fails on SQLite | A new column for the order, filled by the application when the event is stored, replaces `Order`. On SQL Server `Order` is an identity column, which cannot simply be changed |
| F3 Two readers get the same event | A time-limited lease per row |
| F4 One unreadable event fails the batch | Skip it, count attempts, keep the last error |
| F7 Several receivers | One row per event and receiving module; the primary key is `MessageId` alone today |

The migration has to keep events that are still waiting, with their order, and gives them the same empty receiver as above. The program used a separate table with the same columns except the lease, so it did not test
the repair itself. The repair, the lease and the migration were run in the next step ([architecture](architecture.md#the-outbox-between-services)).

### What comes later

- **A separate transaction in the monolith** (`RequiresNew`), to show that the monolith can choose this where it needs it. It fails on SQLite with `database is locked` when
  the caller has already written (run), so this case needs SQL Server.
- **A saga**, as the next step after `try/catch` and the maximum time: the same business logic, plus a component that finishes or undoes a process after a crash. Today that
  is left to the maximum time and to reception, who can confirm again.

## Evidence & open risks

**Evidence.** Model E: `.nevo/local/scratch/probe-changes`, 6 parts (normal, fails, outage, race, pending, lostconfirm) on both databases, with hold ids and proposed changes. That program let claims of one reservation overlap; it was run again with the rule of D16 and with D17 (`probe-changes3`), and the other results stayed the same. It replaces `probe-direct`, where the review found two defects. It uses the real `ICommandDispatcher`, `IEventPublisher` and
transactions of NEvo. Its worker, its endpoint and a REST client that reads the kind of failure are its own, because NEvo lacks them. A crash was simulated by an error
that skips the `catch`. The other models: `probe-hosts`, `probe-options` and `probe-models` in the same folder. None of them is committed.

**Not tested for this comparison** (what was run afterwards is in the [architecture](architecture.md)): each module in its own host (the program had Reservations and Availability only), the list for reception, the repaired outbox table and its migration, several workers at once, permissions and audit, separate migrations per module, growing pauses.

| # | Risk or concern | Answer |
|---|---|---|
| 1 | Reservations depends on Availability being up when split | Wanted: no hold, no reservation. A short time limit for the call, so that the user does not wait long |
| 2 | After a crash the room is blocked for the maximum time | Accepted, and shown in the walkthrough. A shorter time blocks less, but gives reception less time to confirm |
| 3 | After a crash while confirming, or when both answers to a confirmation are lost, the claim is firm although Reservations does not know it, and it does not expire | One more try by the handler; then reception finds it in a list and confirms again or cancels. A saga would finish it |
| 4 | The caller keeps its transaction open during the REST call | Ask the other module last, and keep the time limit short |
| 5 | In the monolith the called module sees the user, when split the calling service (F13) | Check permissions on the command of the user, not on commands between modules. Run later, see [architecture](architecture.md#permissions) |
| 6 | On SQL Server the loser of two simultaneous reservations gets a technical error instead of "room taken" (run) | Turn a version conflict into a refusal, or try once more |
| 7 | Reservations and Availability may disagree about the time | Only Availability decides whether a hold is still valid |

**Databases.** In the monolith all modules share one database and one connection, because one transaction covers them; each has its own `DbContext` and tables. When split, each
host has its own database, and the inbox and the outbox belong to the host. The programs created the tables directly, without migrations.

**Coupling check.** No model needs a reference against the package direction. Reservations knows the commands of Availability; Availability knows the events
`ReservationCancelled` and `PeriodGivenUp`. So the two modules know each other, an accepted trade-off ([architecture](architecture.md#between-the-modules)).
The worker belongs in `NEvo.Messaging` or `NEvo.Messaging.EntityFramework` (Q8). In `NEvo.Messaging` it would need the hosting abstractions, a change of package
references that needs approval. Without the new registration nothing is delivered and queries stay local.

**Documentation affected** beyond the list in the overview: `development.inbox-outbox`, `guides.inbox-outbox` and `development.failure-semantics` for delivery, and
`guides.cross-service-messaging` for "command or event" and for cleaning up after a failed call.

## Direction questions for owner

All answered by the owner on 2026-12-25.

| Question | Answer |
|---|---|
| Model E? | Yes |
| How long may a reservation stay unconfirmed? | 15 minutes, configurable. After that it cannot be confirmed, and the room is free for others. The only exception is a claim that is already firm after a lost answer |
| How is the outbox repaired? | In today's table, with a migration for every application with an outbox |
| What happens to a confirmed reservation when its changed period is not confirmed in time? | It stays confirmed with the old period (D9) |
| Which setups are shown? | Only the full monolith and full microservices (D10) |
| Is F6 still repaired, although the example no longer needs it? | Yes, with a test of the framework (D14) |

## Recommendation

**Model E.** It follows the owner's direction: the same logic in both hosts, one transaction in the monolith, no reservation without a hold, and the outbox for events. It needs
the least new code of all models, in the framework and in the modules, and it shows the cost of a split most clearly.

**Why not C.** It keeps taking reservations while Availability is down, but for that every reservation needs a waiting state and a late answer. The owner does not want a reservation
without a hold.

**Why not A.** It hides the difference between the hosts, which the example should show, and puts outbox, inbox and worker into a monolith that needs none of them.

**Why not B.** The monolith would get the leftovers of a split without being split. As a single case it comes later.

**Not part of the choice.** Queries over REST (R7) are used only for display. Refusals (R8) are essential for Model E: without them the caller cannot tell "room taken" from "Availability is
broken". Both are designed in the API draft.
