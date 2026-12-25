# Solution options

**Decision needed:** how the modules talk to each other, so that a business operation ends the same way in the monolith and in separate
services (Q1 and Q2 of the [overview](overview.md)). Most other choices follow from it.

**Recommendation:** Model A, a durable mailbox between modules in both kinds of hosts. A reservation is stored as `Pending` and gets its answer as
a message. The HTTP endpoint can wait briefly for that answer, so the user normally still sees "confirmed" or "room taken" in the same response.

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
| Keep messages about one thing together | `PartitionKey` in the envelope and in the outbox row | Nothing fills it: `MessageEnvelopeMapper` always passes `null` |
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

The example in all of them: Reservations wants a room, Availability decides.

### Model A: durable mailbox in both hosts

Every message between modules is stored in the transaction of the sender. A delivery worker takes it from there. If the receiving module is in
the same host, the worker calls the message processor; if not, it posts to the other host. The module code cannot see which of the two happened.

```mermaid
sequenceDiagram
    actor U as Reception
    participant R as Reservations
    participant W as Outbox and worker
    participant A as Availability
    U->>R: Request reservation
    R->>W: Reservation is Pending + command "claim room" (one transaction)
    W->>A: Claim room (in process or REST)
    A->>W: Claim + "room claimed", or "claim refused" (one transaction)
    W->>R: Outcome (in process or REST)
    R->>R: Confirmed or Refused
    R-->>U: Outcome, or "accepted" when the waiting time is over
```

**The endpoint may wait.** Without waiting, the user gets "accepted" and reads the status later. With waiting, the endpoint watches the stored status
for a set time after the commit. This is code of the endpoint only: no module changes, and a slow or stopped Availability still ends in
"accepted" and a later answer.

Usage sketch, **not binding**; names and shapes belong to the API draft:

```csharp
// Module code, the same in every host
reservations.Add(Reservation.Request(id, room, period));
return await outbox.SendAsync(new ClaimRoom(id, room, period), ct);

// Host: the only place that knows where a module runs
services.AddOutboxDelivery(d => d.ToHost("availability", uri, typeof(ClaimRoom), typeof(ReleaseClaim)));
```

### Model B: direct command that commits on its own

Reservations calls Availability with a normal command and waits, then stores the reservation. The command always commits separately, also in the
monolith. If Reservations fails between the two steps, a claim stays that belongs to no reservation.

```csharp
[Transactional(TransactionPropagation.Suppress)]                                        // no transaction around the two steps
public sealed record CreateReservation(/* ... */) : Command;

var claim = await commands.DispatchAsync(new ClaimRoom(id, room, period), ct);          // commits in Availability
return claim.IsLeft ? claim : await commands.DispatchAsync(new StoreReservation(id, /* ... */), ct);
```

### Model C: the transport decides

The modules publish and handle events. In the monolith an event is handled at once, in the transaction of the publisher, as NEvo does
today without `AddOutbox()`. Only events for a module in another host go through the outbox.

```csharp
return await events.PublishAsync(new ReservationRequested(id, room, period), ct);   // handled now, or later: depends on the host
```

### Model D: `Pending` first, then a direct command

Like B, but in three steps: store the reservation as `Pending`, call Availability directly, store the outcome. A failure leaves a visible
`Pending` reservation instead of a claim nobody knows. Trying again is safe because the claim carries the id of the reservation. But somebody has
to try again: the user, or a job in the module. Cancelling needs the same care, because releasing a claim is a direct call too.

### What the test programs showed

The same handlers ran in one host and in two; only the registration of the hosts differs. Where one entry is given, both hosts ended the same.

| Situation | A | B | C | D |
|---|---|---|---|---|
| Free room | `Pending`, then `Confirmed` | `Confirmed` at once | **One host:** at once. **Two:** later | `Confirmed` at once |
| Room taken | `Refused` | Refused; **two hosts:** reason lost (F11) | `Refused` | `Refused`; **two hosts:** stays `Pending`, because the refusal is not recognized (F11) |
| Availability fails once | `Confirmed` by itself | Error, nothing stored, no claim | **One host:** error, no reservation. **Two:** `Confirmed` later | Stays `Pending` until somebody tries again |
| Availability stopped (two hosts) | `Confirmed` after its restart | Error, nothing stored | `Confirmed` after its restart | Not run; inferred: stays `Pending` |
| Sender fails | Nothing is sent | **Claim without reservation** | Not run | `Pending` with a claim; trying again finished it with one claim |
| Every message delivered twice | No second claim | Not run | No second claim (two hosts) | Not run |

**Which variant ran.** A is the recommended variant: the *command* `ClaimRoom` through the outbox, an event as the answer, one `DbContext` per module on
one shared connection, a separate delivery table, order per reservation. The variant with events only, two modules in one `DbContext` and today's outbox
table gave the same results where it ran (all rows except "sender fails"). B is the two-step form shown above; its failing and stopped rows were run by the review, on SQLite and LocalDB. B with
the call *inside* the caller's transaction (`RequiresNew`) fails on SQLite with `database is locked`.

**A with a waiting endpoint:** the answer came after 50 to 265 ms, "room taken" included, in both hosts. With Availability stopped the endpoint gave up
after its 1.5 seconds, and the reservation was confirmed after the restart. The times are from one small program with a worker that looks every 20 ms.

## Acceptance criteria coverage

Only the criteria that separate the models. All others, including the queries over REST (AC5), refusals (AC6), the move of the examples (AC7) and
the build (AC9), need the same work in each model. AC15 holds in each: rooms and maintenance are changed by commands that come from the user directly to
the owning module.

| Criterion | A | B | C | D |
|---|---|---|---|---|
| AC1 Same scenario tests against both hosts | Yes | Yes | **Partly**: only while nothing fails | Yes, once refusals are recognized (R8) |
| AC3, AC4 Reliable outbox | Yes, and every host uses it | Yes, but only for side messages | Yes, but the monolith never uses it | As B |
| AC8 The walkthrough shows what changed in the hosts | Yes | Yes | It must also explain why the behaviour changed | Yes |
| AC12 A reservation made while Availability is stopped is finished later | Yes | **No**: the user has to start again | Yes when split | **Only with a job** that tries again |
| AC11 (R14) A cancelled reservation frees the room | Yes, with the rule for order below | Yes, but leftover claims need a cleanup | As A when split | Only if releasing is tried again too |

AC10 depends on how Availability protects a room against two writers, not on the model. It has not been tested yet.

## Differentiating trade-offs (cost, quality, coupling, DX)

| Dimension | A: mailbox | B: direct command | C: transport decides | D: `Pending`, then direct |
|---|---|---|---|---|
| Same result in both hosts (R15) | Yes | Yes | **No** | Yes, with R8 |
| Answer in the same response | Normally, if the endpoint waits | **Always** | Only in the monolith | Normally |
| Dependency at run time | None between modules | Reservations needs Availability to be up | None when split | Reservations needs it to finish, not to accept |
| Who repairs after a failure | The worker tries again; an operator looks at messages that failed for good | The example: claims that expire, or a cleanup job | Rollback or worker, depending on the host | The example: a job per kind of call |
| Identity of the receiving handler | The worker's or service's own, in both hosts | User in the monolith, service when split | As B | As B |
| What the module author must know | Late answers; a refusal is an outcome, not an error | Leftover claims | As A, although the monolith never shows it | Every step can be the last one |
| Framework work beyond what R6 to R8 need anyway | Local delivery; a command through the outbox | None | An event handled here **and** sent elsewhere (F6) | None |
| What a reader learns | Splitting changes only the hosts | Splitting works while everything is up | Splitting changes behaviour | How to build a small delivery mechanism by hand |

R6, R7 and R8 ask for a delivery worker, repaired order, queries over REST and refusals in every model. The choice adds only what the table names under
"Framework work", so the cost of the framework is not a strong argument against A.

### Choices inside Model A

They matter only if A is chosen.

**1. What Reservations sends: a command, answered by an event.** With events only, Availability would have to know Reservations and every later kind of
claim. With the command `ClaimRoom`, dependencies point one way, as in the owner's earlier context map. The price is a new, visible call to send a command
through the outbox. It must not hide behind `ICommandDispatcher`, whose `Right` means "handled" and would silently become "accepted".

**2. A business refusal is an outcome, not a `Left`.** A handler reached through the mailbox answers "room taken" with `Right` and the event `ClaimRefused`.
If it returns `Left`, its event is rolled back with the transaction and the reservation stays `Pending` (run). This differs from the usual NEvo
style and has to be in the guide. The worker protects against mistakes: a refusal it recognizes (R8) is set aside at once, any other `Left`
after a number of attempts. In the program that took one attempt in the monolith and three over REST, where the type is lost today (F11).
Set-aside messages keep their error and are visible to an operator.

**3. After a failure, only messages with the same key wait.**

| Option | Result |
|---|---|
| The worker goes on with everything | A release overtook the failed claim: the reservation was `Cancelled`, but **the claim stayed and blocked the room** (run) |
| The worker stops the whole target | Order is kept, but one bad message stops all others, against AC3 (inferred) |
| **Recommended:** it holds back only messages with the same key, here the reservation | No claim stayed (run), and other reservations went on |

Availability should **also** remember a release that arrives before its claim, by comparing versions. That alone prevented the leftover claim as well
(run), and it still protects the room when an operator sends a set-aside message again by hand. The version is needed anyway for changed periods.

**4. Where delivery data is stored: a separate table.**

| Option | Who needs a migration | Assessment |
|---|---|---|
| Extend today's `OutboxMessages` | **Every** application with an outbox, also one with its own publisher | One table, but it breaks C2 |
| Add a second table with delivery data only | Applications that turn delivery on | Two writes per message and a join; storing a message still fails on SQLite (F5) |
| **Recommended:** a separate table that holds the whole message, one row per message and target | Applications that turn delivery on | C2 holds. F1 to F5 and F7 can be solved there; the program already covers F1, F4 and F5, but not two workers (F3) or two targets (F7). Two formats to maintain; messages still waiting in the old table are not taken over |

One row per target means that a stopped service delays only its own messages. With this option today's table stays as it is, for applications with their
own publisher, and F2 to F5 remain known issues of that table.

**5. Order number: assigned by the application when a message is stored.** 1 to 8 stayed in order in five of five runs on both databases (run). Order is
promised inside one transaction, not between two instances.

**6. Several modules handling one event in one host: own transaction per handler, with the handler inbox.** By default a failing module also rolled
back the other one (run). With `Suppress` on the event, `Required` on the handlers and `EnableHandlerLevel`, the first kept its result and did not run
twice (run). This exists today.

### What Model A means for the databases

In the monolith all modules that send messages share **one database and one connection**, because the mailbox has to commit with them (F14). Each module
keeps its own `DbContext`, tables and migrations, registered with `AddTransactionalDbContext`; that worked with three contexts (run). The inbox and
the delivery table have a context of their own, owned by the hosts, not by a module. A module gets its own database when it moves to its own host.
Existing data is not moved by this change. Separate migrations per context were not tried: the program created the tables directly.

## Evidence & open risks

**Evidence.** Two temporary programs, not committed: `.nevo/local/scratch/probe-models` (B, C, and A with events only) and
`.nevo/local/scratch/probe-options` (recommended A, waiting endpoint, D). Their worker uses existing extension points only, so Model A
needs no change to the message pipeline.

**Not tested:** several workers at once, two simultaneous claims (AC10), permissions and audit with a worker, separate migrations per module.

| # | Risk or concern | Model | Answer |
|---|---|---|---|
| 1 | The user does not see a refusal immediately | A | The waiting endpoint; otherwise the status is readable by id |
| 2 | An outdated answer arrives: a reservation is cancelled while its claim is on the way | A, C | The answer carries the version of the reservation; an old one changes nothing (run) |
| 3 | A claim stays without an active reservation and blocks the room | all | A: choice 3. B: expiry time or cleanup job. D: the release has to be tried again |
| 4 | The worker has no user, so permission checks refuse it unless the host gives it an identity. `NEvo.Messaging` must not reference `NEvo.Authorization` | A | A hook that `NEvo.Messaging.Authorization` or the host fills with `IExecutionIdentityScope`. **Check it first in the API draft** |
| 5 | A message that never succeeds leaves its reservation `Pending`, and later messages with the same key wait | A, C | Attempt count and error state, visible to the operator. No automatic repair without sagas (D1) |
| 6 | Two workers take the same message, or two messages with one key | A, C | A time-limited lease works on every database; row locks such as `READPAST` only on SQL Server. Test on SQL Server (AC3) |
| 7 | **An event can be lost silently.** An event without a handler succeeds, so a host that forgets to name the target marks it as delivered (run) | A, C | The host should fail for a message with neither a target nor a local handler. Decide the exact rule in the API draft |
| 8 | A message stored before a module is taken out still has the old target | A | The API draft decides whether the target is fixed when storing or when delivering. Until then: deliver everything, then split |
| 9 | Waiting endpoints hold requests open while Availability is down | A | A short time limit; the endpoint can also be used without waiting |

**Coupling check.** No model needs a reference against the package direction. The delivery loop belongs in `NEvo.Messaging` or
`NEvo.Messaging.EntityFramework` (Q8), and REST delivery in `NEvo.Messaging.Web` behind an abstraction. A worker in `NEvo.Messaging` would need the
hosting abstractions there, which is a change of package references and needs approval. All of it stays opt-in: without the new registration,
nothing is delivered and queries stay local.

**Documentation affected** by Model A beyond the list in the overview: the outbox contract in `development.inbox-outbox`, delivery guarantees in
`guides.inbox-outbox` and `development.failure-semantics`, and in `guides.cross-service-messaging` asynchronous communication with the rule for refusals.

## Direction questions for owner

None blocks the review of this document. Question 1 has to be answered at the architecture gate; the others have a default.

1. **What should reception see right after asking for a reservation?**

   | Answer | Model |
   |---|---|
   | Normally the result; "accepted" only if Availability is slow or down. Nothing is lost | **A with a waiting endpoint** (default) |
   | Always "accepted", the result later. Simplest endpoint | A without waiting |
   | Always a final result. While Availability is down, no reservation is taken | B |

2. **Does a successful claim confirm the reservation by itself?** Default: yes, and a refused one ends as `Refused`, a new state. In the earlier
   project a person confirms a pending reservation. Keeping that would need two different kinds of "pending".
3. **What happens to a confirmed reservation while a changed period is being checked?** Default: the old period stays claimed until Availability
   has accepted the new one; if it refuses, the reservation stays confirmed with the old period. This refines the draft rule "changing the period
   makes it pending again" in the overview.
4. **May today's outbox table stay as it is, with its known issues, next to the new one?** Default: yes. No existing application has to migrate.
   Repairing it instead means one table for everybody, a migration for every application with an outbox, and an exception to C2.

## Recommendation

**Model A with a waiting endpoint**, and the six choices above.

**Basis.** Two things separate A from the others. A reservation made while Availability is down is finished without help (AC12), and the repair after a
failure is done once, in the framework, instead of in every module. Both hosts ended the same in every situation tested. A uses the inbox and outbox
that D2 asks to complete, in every host, so the monolith tests them as well.

**Why not B.** It also behaves the same in both hosts and is simpler to read. But no reservation can be made while Availability is down, and a failure between
its steps leaves a blocked room that the example has to clean up. It is the right choice only if the answer must always be final.

**Why not C.** The same failure ends without a reservation in one host and with a confirmed one in the other. That is the problem described in F12,
moved from commands to events.

**Why not D.** It is better than B: nothing is left without a trace. But to meet AC12 and R14 it needs a stored intention and a job that tries again, for claims
and for releases. That is an outbox built by hand in a module, next to the one R6 completes in the framework.

**Not part of the choice.** Queries over REST (R7) stay synchronous in every model and are used only for display. Refusals (R8) are needed in every model, and
Model A uses both halves: the 4xx status at the HTTP endpoints, and recognition by a caller in another host for queries between hosts and for the
worker (choice 2). Both are designed in the API draft.
