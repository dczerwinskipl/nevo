# Solution options

**Decision needed:** how the modules talk to each other, so that a business operation ends the same way in the monolith and in separate
services (Q1 and Q2 of the [overview](overview.md)). Most other choices follow from it.

**Recommendation:** Model C. Modules in one host work in **one transaction**, without outbox or inbox. Messages to a module in another host go through
the outbox. The module code is the same in both cases; the host decides. This follows the owner's direction of the last review: "The monolith probably
does not need an outbox at all, because everything should close in one transaction."

Earlier versions recommended Model A, an outbox in every host. The last test shows that A and C can share all module code, so the outbox in the
monolith is an extra that can be left out.

In this document, *run* means observed in a temporary program on SQLite and on SQL Server LocalDB; *read* means seen in the source or
documentation; *inferred* means a conclusion that nothing has tested yet. F, R, AC, C, D and Q numbers are those of the overview.

## Existing solutions & framework constraints

**What NEvo already has**

| Need | Already there | Missing |
|---|---|---|
| Save a message with the business change | `OutboxMessagePublishStrategy`, `EntityFrameworkMessageOutbox` | Only events use it. A command cannot be sent through the outbox |
| Ignore a repeated message | `InboxMessageProcessingMiddleware`, per message or per handler | Nothing |
| Handle a stored message in its own transaction | `IMessageProcessor`, `IMessageContextAccessor.BeginScope` | A loop that does it (F1, F8) |
| Send a stored message to another host | `IRestMessageClientFactory` and `POST /dispatch` | More than one target per message type (F7) |
| Keep messages about one thing together | `PartitionKey` in the envelope and in the outbox row; `PartitionKeyAttribute`, `PartitionKeyTypeAttribute` and `IPartitionProvider` | Nothing uses them: `MessageEnvelopeMapper` always passes `null`. The API draft decides between using them and something new |
| Send a query to another host | `IExternalMessageDispatchStrategy` declares `DispatchAsync<TResult>`, and the REST strategy implements it | `QueryDispatcher` never uses it (F9); the endpoint cannot answer (F10) |
| Isolate a called command | `[Transactional(RequiresNew)]`, `[Transactional(Suppress)]` | Nothing |

`IMessageBus` with `MessageBusPublishStrategy` exists too, but nothing in the repository implements it (read).

**What .NET has.** `BackgroundService`, `PeriodicTimer` and `TimeProvider` are enough for a delivery loop. `System.Threading.Channels` is not:
it loses its content when the process stops. `Microsoft.Extensions.Hosting.Abstractions` is already referenced by `NEvo.EntityFramework`,
not by `NEvo.Messaging`.

**What NuGet has.** No package in `Directory.Packages.props` delivers messages. MassTransit, Wolverine, NServiceBus and CAP bring their own
outbox, but also their own handler pipeline. They would replace the part of NEvo that the example has to show, and C3 requires approval for a
new package. Not considered further.

**Fixed by the repository**

- There is no transaction across two connections ([transaction model](../../../docs/development/transaction-model.md)). A model that needs
  one is not possible.
- A joined command that returns `Left` always rolls back the shared transaction, even if the caller handles the error
  ([failure semantics](../../../docs/development/failure-semantics.md)).
- A message from another process runs under the identity of the receiving side, never of the user
  ([ADR-0002](../../../docs/decisions/ADR-0002-authorization-model.md)).
- A host has one inbox context and one outbox context (F14), and an outbox that cannot join the transaction of the sender is rejected
  ([inbox and outbox](../../../docs/development/inbox-outbox.md)).

## Candidate models

The example in all of them: Reservations wants a room, Availability decides. The letters are those of the earlier versions.

### Models A and C: one way to write modules, two ways to run them

A module sends the command `ClaimRoom` and gets the answer as an event. It never knows where the other module runs. The host decides how a message to a
module **in the same host** travels:

| | Module in the same host | Module in another host |
|---|---|---|
| **C: transaction inside, mailbox outside** | Handled at once, in the transaction of the sender | Stored with the change, delivered by a worker over REST |
| **A: mailbox everywhere** | Stored with the change, delivered by a worker in process | Stored with the change, delivered by a worker over REST |

```mermaid
sequenceDiagram
    actor U as Reception
    participant R as Reservations
    participant A as Availability
    rect rgb(235, 245, 235)
    note over R,A: Model C, monolith: one transaction
    U->>R: Request reservation
    R->>A: ClaimRoom
    A->>R: RoomClaimed or ClaimRefused
    R-->>U: Confirmed or Refused
    end
    rect rgb(235, 240, 250)
    note over R,A: Model C, two hosts (Model A: in every host)
    U->>R: Request reservation
    R->>R: Pending + ClaimRoom in the outbox
    R->>A: Worker delivers ClaimRoom
    A->>A: Claim + RoomClaimed in the outbox
    A->>R: Worker delivers RoomClaimed
    R-->>U: Outcome, or "accepted" when the waiting time is over
    end
```

Usage sketch, **not binding**; names and shapes belong to the API draft:

```csharp
// Module code, the same in every host and in both models
reservations.Add(Reservation.Request(id, room, period));
return await messages.SendAsync(new ClaimRoom(id, room, period), ct);      // sending is the last step

// Monolith, Model C: nothing to register. Host without Availability:
services.AddOutboxDelivery(d => d.To("availability", uri, typeof(ClaimRoom), typeof(ReleaseClaim)));
```

**The endpoint may wait.** It commits, then watches the stored status for a set time. In the monolith of Model C the status is final at once. Between hosts the
answer usually comes while the endpoint waits; if not, the user gets "accepted" and reads the status later. The same endpoint code serves both.

**What a module author must respect** so that the same code works both ways:

1. Sending is the last step of a handler. In one transaction the answer arrives *before* `SendAsync` returns, and later changes could overwrite it (inferred).
2. A business refusal is an outcome with its own event, not a `Left` (choice 2).
3. The state `Pending` and late answers belong to the domain model, although the monolith of Model C never leaves a reservation pending.
4. Permissions are checked on the command of the user, not on messages between modules. In one transaction these run as the user, from another
   host as the service (F13).

### Model B: direct command that commits on its own

Reservations calls Availability with a normal command and waits, then stores the reservation. The command always commits separately, also in the
monolith. If Reservations fails between the two steps, a claim stays that belongs to no reservation.

```csharp
[Transactional(TransactionPropagation.Suppress)]                                        // no transaction around the two steps
public sealed record CreateReservation(/* ... */) : Command;

var claim = await commands.DispatchAsync(new ClaimRoom(id, room, period), ct);          // commits in Availability
return claim.IsLeft ? claim : await commands.DispatchAsync(new StoreReservation(id, /* ... */), ct);
```

### Model D: `Pending` first, then a direct command

Like B, but in three steps: store the reservation as `Pending`, call Availability directly, store the outcome. A failure leaves a visible
`Pending` reservation instead of a claim nobody knows. Trying again is safe because the claim carries the id of the reservation. But somebody has
to try again: the user, or a job in the module. Cancelling needs the same care, because releasing a claim is a direct call too.

### What the test programs showed

A and C ran with identical module code: `ClaimRoom` and `ReleaseClaim` as commands, answers as events, one `DbContext` per module on one shared connection, a
separate delivery table. With **two hosts** both models behave the same in the first six rows. A message that cannot be handled is set aside after **three** attempts.

| Situation | C, monolith | A, monolith | A and C, two hosts |
|---|---|---|---|
| Free room; taken room | `Confirmed`; `Refused`, both at once. **No message stored** | `Pending`, then the same | `Pending`, then the same |
| Cancelled, then the freed days reserved again | Works | Works | Works |
| Sender fails after sending | Nothing stored, no claim | Nothing stored, no claim | Nothing stored, no claim |
| Availability fails six times in a row, temporarily | **Error, nothing stored**; the user tries again | `Confirmed` by itself | `Confirmed` by itself |
| Availability can never handle the claim | **Error, nothing stored** | Stays `Pending`, message set aside | Stays `Pending`, message set aside |
| Availability stopped during eight tries, then started | Does not apply | Does not apply | `Confirmed` |
| One event for two modules, one of them fails | Error, neither module handles it | Neither handles it, tried again | **C:** error if the failing module is in the sender's host. **A:** the other module handles it |

| Situation | B | D |
|---|---|---|
| Free room | `Confirmed` at once | `Confirmed` at once |
| Room taken | Refused; **two hosts:** reason lost (F11) | `Refused`; **two hosts:** stays `Pending`, because the refusal is not recognized (F11) |
| Availability fails once | Error, nothing stored, no claim | Stays `Pending` until somebody tries again |
| Availability stopped (two hosts) | Error, nothing stored | Not run; inferred: stays `Pending` |
| Sender fails after the claim | **Claim without reservation** | `Pending` with a claim; trying again finished it with one claim |

B is the two-step form shown above; its failing and stopped rows were run by the review. B with the call *inside* the caller's transaction (`RequiresNew`)
fails on SQLite with `database is locked`.

**Waiting endpoint:** the answer, "room taken" included, came after 12 to 15 ms in the monolith of C and after 50 to 265 ms wherever a worker delivers. With
Availability stopped the endpoint gave up after its 1.5 seconds, and the reservation was confirmed after the restart. The times are from small programs
with a worker that looks every 20 ms.

## Acceptance criteria coverage

Only the criteria that separate the models. All others, including the queries over REST (AC5), refusals (AC6), the move of the examples (AC7) and
the build (AC9), need the same work in each model. AC15 holds in each: rooms and maintenance are changed by commands that come from the user directly to
the owning module.

| Criterion | C | A | B | D |
|---|---|---|---|---|
| AC1 Same scenario tests against both hosts | Yes for results and refusals. Tests of a failing module differ | Yes | Yes | Yes, once refusals are recognized (R8) |
| AC3, AC4 Reliable outbox | Yes; tested with split hosts and in the framework, not by the monolith | Yes, used by every host | Yes, but only for side messages | As B |
| AC8 The walkthrough shows what changed in the hosts | Yes, and what a split adds: outbox, inbox, worker | Yes | Yes | Yes |
| AC11 (R14) A cancelled reservation frees the room | Yes | Yes, with choice 3 | Yes, but leftover claims need a cleanup | Only if releasing is tried again too |
| AC12 A reservation made while Availability is stopped is finished later | Yes (only possible when split) | Yes | **No** | **Only with a job** that tries again |

**R15 decides between A and C, and it is a draft.** It asks for the same result "also when the other module refuses or is temporarily unavailable".
C meets it for refusals. For a failing module it does not: the monolith answers with an error and stores nothing, separate hosts finish the
reservation later. Question 2 asks the owner how R15 is meant. AC10 depends on how Availability protects a room against two writers, not on the
model; it has not been tested yet.

## Differentiating trade-offs (cost, quality, coupling, DX)

| Dimension | C: transaction inside, mailbox outside | A: mailbox everywhere | B: direct command | D: `Pending`, then direct |
|---|---|---|---|---|
| Infrastructure in the monolith | **None**: no outbox, inbox or worker | Outbox, inbox, worker | Outbox for side messages | As B |
| Fits D2 ("only where splitting needs it") | **Yes** | Goes further | Yes | Yes |
| Answer in the same response | Monolith always; split normally, if the endpoint waits | Normally, if the endpoint waits | **Always** | Normally |
| When one module fails | Monolith: everything rolls back, the user tries again. Split: the worker tries again | The worker tries again | Leftover claims; the example cleans up | A job per kind of call in the example |
| Coupling in the monolith | A failing module also fails the one that called it, and one transaction holds the locks of both | Modules fail independently | Reservations needs Availability | Reservations needs it to finish |
| Identity of the receiving handler | User in the monolith, service when split | The worker's or service's own | User in the monolith, service when split | As B |
| Framework work beyond what R6 to R8 need anyway | Decide per receiver: now or through the outbox (F6) | Local delivery, and **an identity for the worker** | None | None |
| Finding mistakes early | A module that only works in one transaction is noticed when the split hosts are tested | Noticed in the monolith | Noticed in both | Noticed in both |
| What a reader learns | You pay for distribution when you distribute | Splitting changes only the hosts | Splitting works while everything is up | How to build a small delivery mechanism by hand |

**Changing between A and C is a setting of the host.** In the program one flag switched between them and no module changed (run). So the choice is easy to
reverse, and a host could use the mailbox inside as well if that is ever needed. B and D need other module code.

### Choices for messages between hosts

They apply to Model C as soon as a module is taken out, and to Model A in every host.

**1. What Reservations sends: a command, answered by an event.** With events only, Availability would have to know Reservations and every later kind of
claim. With the command `ClaimRoom`, dependencies point one way, as in the owner's earlier context map. The price is a new, visible call to send a command.
It must not hide behind `ICommandDispatcher`, whose `Right` means "handled" and would silently become "accepted".

**2. A business refusal is an outcome, and failures are told apart.** A handler answers "room taken" with `Right` and the event `ClaimRefused`. If it returns
`Left`, its event is rolled back and the reservation stays `Pending` between hosts, or is not stored at all in the monolith of C (run). This differs from the
usual NEvo style and has to be in the guide. The worker treats what goes wrong in four ways:

| What happened | How the worker sees it over REST | What it does |
|---|---|---|
| The other host cannot be reached | No connection, or 502, 503 or 504 that does not come from NEvo | **The whole target waits**, with growing pauses and **without a limit** |
| The receiver cannot work now, for example its database is down | 503 with a NEvo problem type | Messages with this key wait, without a limit. A message that is stuck for long is shown to an operator |
| The message cannot be handled | Any other error | Counts attempts, then sets the message aside with its error |
| A refusal came as a `Left` by mistake | 4xx with a NEvo problem type (R8) | Sets it aside at once |

Run with a limit of three: eight tries against a stopped host and six temporary failures both ended `Confirmed`; a message that could not be handled was
set aside after three attempts, a refusal after one. The pauses were not modelled. Today `/dispatch` answers 500 for all of this and the REST client drops the
status and the body (F11), so this rule needs the work of R8 at both ends. In the program its own endpoint did that.

**3. After a failure, only messages with the same key and the same receiving module wait.**

| Option | Result |
|---|---|
| The worker goes on with everything | A release overtook the failed claim: the reservation was `Cancelled`, but **the claim stayed and blocked the room** (run) |
| The worker stops the whole target | Order is kept, but one bad message stops all others, against AC3 (inferred) |
| Same key only, here the reservation | In the monolith of A a failed *answer to Reservations* held back the *release to Availability*, and the claim stayed (run by the review) |
| **Recommended:** same key **and** same receiver | No claim stayed in any of the four setups (run) |

The receiver is the **module**, not the host. Hosts name it when they register a target, and two modules may have the same address. The monolith of C has no
stored messages, so the question does not arise there.

Availability should **also** remember a release that arrives before its claim, by comparing versions. That alone prevented the leftover claim in the first
row as well (run), and it still protects the room when an operator sends a set-aside message again by hand.

**4. Where delivery data is stored: a separate table.**

| Option | Who needs a migration | Assessment |
|---|---|---|
| Extend today's `OutboxMessages` | **Every** application with an outbox, also one with its own publisher | One table, but it breaks C2 |
| Add a second table with delivery data only | Applications that turn delivery on | Two writes per message and a join; storing a message still fails on SQLite (F5) |
| **Recommended:** a separate table that holds the whole message, one row per message and receiving module | Applications that turn delivery on | C2 holds. F1 to F5 and F7 can be solved there; the programs already cover F1, F2, F5, F7 and the error state of F4, but not two workers (F3) or an unreadable row (F4). Two formats to maintain; messages still waiting in the old table are not taken over |

A stopped service then delays only its own messages. An event for two modules behind one address arrives twice; the inbox skips the second (run in the
monolith of A). The monolith of C needs neither table.

**What today's `OutboxMessages` table can still get without a migration:**

| Finding | Needs a schema change? | Proposal |
|---|---|---|
| F1 Nothing marks a message as sent | No: `Status` already has `Published`. A new member of `IMessageOutbox` would break other implementations | Leave it; delivery uses the new table |
| F2 Order is lost | Yes on SQL Server: `Order` is an identity column | Known issue |
| F3 Two readers get the same message | Yes for a lease. Row locks need none, but work only on SQL Server | Known issue |
| F4 One unreadable message fails the batch | **No** for skipping and reporting it; yes for an attempt count | **Repair** the skipping |
| F5 Storing fails on SQLite | **Probably not**: the value could come from the application on SQLite only (inferred) | **Repair** |

**5. Order number: assigned by the application when a message is stored.** 1 to 8 stayed in order in five of five runs on both databases (run). Order is
promised inside one transaction, not between two instances.

**6. Several modules handling one event in one host: own transaction per handler, with the handler inbox.** By default a failing module also rolled
back the other one (run). This is for messages that arrive from outside; inside the transaction of a sender, C keeps everything together on purpose.
With `Suppress` on the event, `Required` on the handlers and `EnableHandlerLevel`, the first kept its result and did not run
twice (run). This exists today.

### What this means for the databases

In the monolith all modules share **one database and one connection**: in Model C because one transaction covers them, in Model A because the mailbox has to
commit with them (F14). Each module keeps its own `DbContext`, tables and migrations, registered with `AddTransactionalDbContext`; that worked (run). In
split hosts the inbox and the delivery table have a context of their own, owned by the host, not by a module. A module gets its own database when it moves to
its own host. Existing data is not moved by this change. Separate migrations per context were not tried: the programs created the tables directly.

## Evidence & open risks

**Evidence.** Three temporary programs, not committed, under `.nevo/local/scratch`: `probe-hosts` (A and C with the same module code, kinds of failure, receivers),
`probe-options` (D, order after a failure, waiting while Availability is stopped) and `probe-models` (B, order numbers, two handlers of one event). Their
worker uses existing extension points only, so neither model needs a change to the message pipeline.

**Not tested:** several workers at once, two simultaneous claims (AC10), permissions and audit, separate migrations per module, a third host.

| # | Risk or concern | Model | Answer |
|---|---|---|---|
| 1 | A module works in one transaction and breaks when it is split | C | The same scenario tests run against split hosts from the first module on. Tests of failures are written per kind of host |
| 2 | An outdated answer arrives: a reservation is cancelled while its claim is on the way | A, C split | The answer carries the version of the reservation; an old one changes nothing (run) |
| 3 | A claim stays without an active reservation and blocks the room | A, B, D, C split | A and C: choice 3. B: expiry time or cleanup job. D: the release has to be tried again |
| 4 | The worker has no user, so permission checks refuse what it handles in process | A | An identity for the worker, given by the host. In C the worker only sends, and the receiver sees the service as ServiceB does today |
| 5 | A message that cannot be handled leaves its reservation `Pending` | A, C split | Error state, visible to an operator. No automatic repair without sagas (D1) |
| 6 | Two workers take the same message, or two messages with one key | A, C split | A time-limited lease works on every database; row locks such as `READPAST` only on SQL Server. Test on SQL Server (AC3) |
| 7 | **An event can be lost silently.** An event without a handler succeeds, so a host that forgets a target drops it (run) | A, C | The host should fail for a message with neither a target nor a local handler. Decide the exact rule in the API draft |
| 8 | A message stored before a module moves still has the old target | A, C split | The API draft decides whether the target is fixed when storing or when delivering. From the monolith of C nothing is left waiting |
| 9 | Waiting endpoints hold requests open while Availability is down | A, C split | A short time limit; the endpoint can also be used without waiting |
| 10 | The audit names the user for a claim in the monolith and the service when split | C | Accepted (F13): AC15 covers rooms and maintenance, which the user changes directly |

**Coupling check.** No model needs a reference against the package direction. The delivery loop belongs in `NEvo.Messaging` or
`NEvo.Messaging.EntityFramework` (Q8), and REST delivery in `NEvo.Messaging.Web` behind an abstraction. A worker in `NEvo.Messaging` would need the
hosting abstractions there, which is a change of package references and needs approval. All of it stays opt-in: without the new registration,
nothing is delivered and queries stay local.

**Documentation affected** by Models A and C beyond the list in the overview: the outbox contract in `development.inbox-outbox`, delivery guarantees in
`guides.inbox-outbox` and `development.failure-semantics`, and in `guides.cross-service-messaging` asynchronous communication with the rule for refusals.

## Direction questions for owner

None blocks the review of this document. Question 1 has to be answered at the architecture gate; the others have a default.

1. **How should modules in the monolith work together?**

   | Answer | Model |
   |---|---|
   | In one transaction; outbox and inbox only between hosts | **C** (default, the owner's direction) |
   | Through the outbox as well, so that the monolith behaves like separate services also when a module fails | A |
   | A final answer always, also when split. While Availability is down, no reservation is taken | B |

2. **How is R15 meant?** Default: the same result in normal cases and for refusals. When a module *fails*, the monolith may answer with an error and store
   nothing, while separate hosts finish later. If failures must also end the same, the answer to question 1 is A.
3. **May an endpoint wait briefly for the outcome when modules are split?** Default: yes. Otherwise reception always sees "accepted" there and reads the
   result later.
4. **Does a successful claim confirm the reservation by itself?** Default: yes, and a refused one ends as `Refused`, a new state. In the earlier
   project a person confirms a pending reservation. Keeping that would need two different kinds of "pending".
5. **What happens to a confirmed reservation while a changed period is being checked?** Default: the old period stays claimed until Availability
   has accepted the new one; if it refuses, the reservation stays confirmed with the old period. This refines the draft rule "changing the period
   makes it pending again" in the overview.
6. **May F2 and F3 stay known issues of today's outbox table, while F4 (skipping) and F5 are repaired and delivery gets its own table?** Default: yes. No
   existing application has to migrate. Repairing everything in place means a migration for every application with an outbox, and an exception to C2.

## Recommendation

**Model C**, with an endpoint that may wait and the six choices for messages between hosts.

**Basis.** The goal is to take a module out without rewriting it. A and C both reach that with the same module code (run). C is the one that adds nothing to the
monolith: no outbox, no inbox, no worker and no identity for one. That fits D2, the owner's direction, and NEvo's principle that a simple service must not
need the full messaging stack. It also shows more clearly what a split costs. If the monolith needs the mailbox later, that is a host setting.

**What the owner accepts with C.** When a module fails, the monolith answers with an error and stores nothing, while separate hosts finish later. Modules carry
the state `Pending` for a case the monolith does not have. The outbox is exercised by the tests of the split hosts, not by the monolith.

**Why not A.** It behaves the same in both kinds of hosts also when a module fails, and modules fail independently. In one process with one database that case is
rare, and the clean error is acceptable. It is the right choice if question 2 is answered with "failures too".

**Why not B.** It is simple to read, but no reservation can be made while Availability is down (AC12), and a failure between its steps leaves a blocked room
that the example has to clean up.

**Why not D.** To meet AC12 and R14 it needs a stored intention and a job that tries again, for claims and for releases. That is an outbox built by hand in a
module, next to the one R6 completes in the framework.

**Not part of the choice.** Queries over REST (R7) stay synchronous in every model and are used only for display. Refusals (R8) are needed in every model: the
4xx status at the HTTP endpoints, and recognition by a caller in another host for queries and for the worker (choice 2). Both are designed in the API draft.
