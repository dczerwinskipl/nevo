# Solution options

**Decision needed:** how the modules talk to each other, so that a business operation ends the same way in the monolith and in separate
services (Q1 and Q2 of the [overview](overview.md)). Most other choices follow from it.

**Recommendation:** Model A, a durable mailbox between modules in both kinds of hosts. Its price is that a reservation is first `Pending`
and gets its answer a moment later, also in the monolith.

In this document, *run* means observed in a temporary program at commit `045b107d` on SQLite and on SQL Server LocalDB; *read* means seen in
the source or documentation; *inferred* means a conclusion that nothing has tested yet. F, R, AC, C and D numbers are those of the overview.

## Existing solutions & framework constraints

**What NEvo already has**

| Need | Already there | Missing |
|---|---|---|
| Save a message with the business change | `OutboxMessagePublishStrategy`, `EntityFrameworkMessageOutbox` | Only events use it. A command cannot be sent through the outbox |
| Ignore a repeated message | `InboxMessageProcessingMiddleware`, per message or per handler | Nothing |
| Handle a stored message in its own transaction | `IMessageProcessor`, `IMessageContextAccessor.BeginScope` | A loop that does it (F1, F8) |
| Send a stored message to another host | `IRestMessageClientFactory` and `POST /dispatch` | More than one target per message type (F7) |
| Send a query to another host | `IExternalMessageDispatchStrategy` already declares `DispatchAsync<TResult>`, and the REST strategy implements it | `QueryDispatcher` never uses it (F9); the endpoint cannot answer (F10) |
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

## Candidate models

The example in all three: Reservations wants a room, Availability decides.

### Model A: durable mailbox in both hosts

Every message between modules is written to the outbox in the transaction of the sender. A delivery worker takes it from there. If the
receiving module is in the same host, the worker calls the message processor; if not, it posts to the other host. The module code cannot
see which of the two happened.

```mermaid
sequenceDiagram
    actor U as Reception
    participant R as Reservations
    participant W as Outbox and worker
    participant A as Availability
    U->>R: Request reservation
    R->>W: Reservation is Pending + "claim room" (one transaction)
    R-->>U: Accepted
    W->>A: Claim room (in process or REST)
    A->>W: Claim + "room claimed", or "claim refused" (one transaction)
    W->>R: Outcome (in process or REST)
    R->>R: Confirmed or Refused
```

Usage sketch, **not binding**; names and shapes belong to the API draft:

```csharp
// Module code, the same in every host
reservations.Add(Reservation.Request(id, room, period));
return await outbox.SendAsync(new ClaimRoom(id, room, period), ct);

// Host: the only place that knows where a module runs
services.AddOutboxDelivery(d => d.ToHost("availability", uri, typeof(ClaimRoom), typeof(ReleaseClaim)));  // left out: delivered locally
```

### Model B: direct command that commits on its own

Reservations calls Availability with a normal command and waits. The command always commits separately, also in the monolith, so both hosts
behave alike. The user gets the answer at once. If Reservations fails after the claim, the claim stays and has to be cleaned up.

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

### What the test program showed

The same handlers ran in one host and in two. For A and C only the registration of the hosts differs.

| Situation | A, one host | A, two hosts | B, one host | B, two hosts | C, one host | C, two hosts |
|---|---|---|---|---|---|---|
| Free room | `Pending`, then `Confirmed` | the same | `Confirmed` at once | the same | `Confirmed` at once | `Pending`, then `Confirmed` |
| Room taken | `Refused` | the same | Refused with the reason | **Reason lost** (F11) | `Refused` | the same |
| Availability fails for a while | `Confirmed` after it recovers | the same | not run | not run | **Error, no reservation** | `Confirmed` after it recovers |
| Availability is stopped | does not apply | `Confirmed` after its restart | does not apply | not run | does not apply | `Confirmed` after its restart |
| Caller fails after the claim | cannot happen | cannot happen | **Claim stays** | **Claim stays** | not run | cannot happen |
| Every message delivered twice | No second claim | the same | not run | not run | does not apply | No second claim |

"Cannot happen" follows from the design: the claim is only requested when the reservation is committed.

## Acceptance criteria coverage

Only the criteria that separate the models. All others, including the queries over REST (AC5), refusals (AC6), the move of the examples
(AC7) and the build (AC9), need the same work in each model.

| Criterion | A | B | C |
|---|---|---|---|
| AC1 Same scenario tests against both hosts | Yes | Yes | **Partly**: the tests pass only while nothing fails |
| AC3, AC4 Reliable outbox | Yes, and every host uses it | Yes, but only for side messages (room list, released claims) | Yes, but the monolith never uses it |
| AC8 The walkthrough shows what changed in the hosts | Yes | Yes | Yes, but it must also explain why the behaviour changed |
| AC10 One of two simultaneous reservations is confirmed | Yes | Yes | Yes |
| AC12 A reservation made while Availability is stopped is finished later | Yes | **No**: the user gets an error and has to try again | Yes when split |
| AC13 A message delivered twice changes the module once | Yes | Yes, through the inbox | Yes when split |
| AC15 Audit names the same person in both hosts | Yes | Different for work started by another module (F13) | Different for work started by another module (F13) |

AC10 depends on how Availability protects a room against two writers, not on the model. It has not been tested yet.

## Differentiating trade-offs (cost, quality, coupling, DX)

| Dimension | A: mailbox | B: direct command | C: transport decides |
|---|---|---|---|
| Same result in both hosts (R15) | **Yes, also in failures** | Yes, also the same leftovers | **No** |
| Answer to the user | Later; the client reads the status again | **At once**, 4xx with a reason | At once in the monolith, later when split |
| Dependency at run time | None between modules | Reservations needs Availability to be up | None when split; shared transaction in the monolith |
| Who cleans up after a failure | Nobody: the message is delivered again | The example: claims with an expiry time, or a cleanup job | Rollback or redelivery, depending on the host |
| Identity of the receiving handler | The worker's or service's own, in both hosts | User in the monolith, service when split | User in the monolith, service when split |
| Domain | An extra state while waiting, and late answers to handle | Simplest reservation, but the claim needs a life of its own | The states of A, although the monolith never shows them |
| SQLite | Works (run) | Call inside a transaction fails with `database is locked` (run); only the two-step form works | Works (run) |
| Framework work beyond what R6 needs anyway | Local delivery; sending a command through the outbox | None | An event handled here **and** sent elsewhere (F6) |
| What a reader learns | Splitting changes only the hosts | Splitting works while everything is up | Splitting changes behaviour |

**How far the framework work differs.** R6, R7 and R8 ask for a delivery worker, repaired order, queries over REST and refusals in every
model. The choice adds only what the table names under
"Framework work", so the cost of the framework is not a strong argument for B or C.

**Changing the choice later.** From A to B or C is possible for one interaction at a time, because the domain already copes with a late
answer. From B to A changes the domain model, the HTTP answers and the tests (inferred).

### Choices inside Model A

They matter only if A is chosen. The recommendation is the first option in each row.

| Choice | Recommended | Alternative | Why |
|---|---|---|---|
| What Reservations sends | A **command** `ClaimRoom`, answered by an event of Availability | Only events: Availability handles `ReservationRequested` | With events only, Availability has to know Reservations and every later kind of claim. With the command, dependencies point one way, as in the owner's earlier context map. The price is a new way to send a command through the outbox |
| Rows in the outbox | One **per message and target** | One per message | One stopped service then delays only its own messages, and F7 is solved. The primary key is `MessageId` today, so **every application with an outbox needs a migration**; F3 and F4 need new columns in either case |
| Several modules handling one event in one host | Own transaction per handler, with the handler inbox | One transaction for all, the default | By default a failing module also rolled back the other one (run). With `Suppress` on the event, `Required` on the handlers and `EnableHandlerLevel`, the first kept its result and did not run twice (run). It exists today |
| Order (F2, F5) | Number assigned by the application when a message is published | Number assigned by the database | 1 to 8 stayed in order in five of five runs on both databases (run). The column is an identity on SQL Server today, which a migration cannot simply switch off; a new column may be easier (inferred). Order is promised only inside one transaction, not between instances |

A command through the outbox must not hide behind `ICommandDispatcher`: its `Right` means "handled", and would silently become "accepted".
It needs its own, visible call.

## Evidence & open risks

**Evidence.** The program is in `.nevo/local/scratch/probe-models` (not committed). It contains the missing delivery loop in about 25 lines
on existing extension points, so Model A needs no change to the message pipeline. It has one worker, no authorization, no audit and two
modules in one `DbContext`.

**Risks and concerns the models introduce**

| # | Concern | Model | Answer |
|---|---|---|---|
| 1 | The user does not see a refusal immediately | A | The status is readable by id, and the walkthrough shows it. Waking the worker after a commit keeps the wait short (inferred) |
| 2 | A late or reordered answer: a reservation is cancelled while its claim is on the way | A, C | A claim carries the version of the reservation; an outdated answer changes nothing. Needs tests of the domain model |
| 3 | The worker has no user, so permission checks refuse it unless the host gives it an identity. `NEvo.Messaging` must not reference `NEvo.Authorization` | A | A hook that `NEvo.Messaging.Authorization` or the host fills with `IExecutionIdentityScope`. **Not tested**: check it first in the API draft |
| 4 | A message that never succeeds, or a module that is down for long, leaves reservations `Pending` | A, C | Attempt count and error state (F4), visible to the operator. No automatic repair without sagas (D1) |
| 5 | Two workers and one order per target | A, C | A time-limited lease on the rows works on every database; row locks such as `READPAST` are only for SQL Server. Test on SQL Server (AC3) |
| 6 | Claims without a reservation block rooms | B | Expiry time or cleanup job, otherwise the room stays blocked |
| 7 | The user's name is missing in audit entries of work done through a message | all | Commands that change rooms and maintenance come directly from the user to the module that owns them, so AC15 holds. The claim itself is audited as the service |

**Coupling check.** No model needs a reference against the package direction. The delivery loop belongs in `NEvo.Messaging` or
`NEvo.Messaging.EntityFramework` (Q8), and REST delivery in `NEvo.Messaging.Web` behind an abstraction. A worker in `NEvo.Messaging` would need the
hosting abstractions there, which is a change of package references and needs approval. All of it stays opt-in: without the new registration,
nothing is delivered and queries stay local.

**Documentation affected** by Model A beyond the list in the overview: the outbox contract in `development.inbox-outbox`, delivery guarantees in
`guides.inbox-outbox` and `development.failure-semantics`, and a new example of asynchronous communication in `guides.cross-service-messaging`.

## Direction questions for owner

None blocks the review of this document. Question 1 has to be answered at the architecture gate; the others have a default.

1. **May a reservation be `Pending` first and get its answer a moment later, also in the monolith?** Yes means Model A. If the reception must
   see "room taken" in the same response, choose Model B and accept that nothing can be reserved while Availability is down.
2. **Does a successful claim confirm the reservation by itself?** Default: yes, and a refused one ends as `Refused`, a new state. In the earlier
   project a person confirms a pending reservation. Keeping that would need two different kinds of "pending".
3. **What happens to a confirmed reservation while a changed period is being checked?** Default: the old period stays claimed until Availability
   has accepted the new one; if it refuses, the reservation stays confirmed with the old period. This refines the draft rule "changing the period
   makes it pending again" in the overview.
4. **May every application with an outbox need a migration?** Default: yes. F3 and F4 cannot be solved without one.

## Recommendation

**Model A**, with the four recommended choices above.

**Basis.** The goal of this change is to show that a module can be taken out without rewriting anything. A is the only model that gave the same
result in both hosts in every situation tested, including a failing and a stopped Availability, and the only one that meets both R15 and
AC12. It uses the inbox and outbox that D2 asks to complete, in every host, so the monolith tests them as well.

**Why not B.** It is simpler to read and gives the user an immediate answer. But Reservations stops when Availability is down (AC12), and a failure
between the two steps leaves a blocked room that the example has to clean up. It stays the right choice if question 1 is answered with no.

**Why not C.** It is the least work in the monolith, but the same failure ends without a reservation in one host and with a confirmed one in the
other. That is the problem described in F12, moved from commands to events.

**Not part of the choice.** Queries over REST (R7) stay synchronous in every model and are used only for display. Refusals with a 4xx status (R8)
are needed in every model for the HTTP endpoints. Both are designed in the API draft.
