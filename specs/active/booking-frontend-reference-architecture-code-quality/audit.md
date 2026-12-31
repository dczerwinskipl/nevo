# Audit of the examples

First pass, made on 2026-12-31 at commit `bf612d23` for the [brief of the owner](audit-brief.md), accepted by the owner in principle and
corrected after their [clarifications](audit-brief.md#clarifications-to-the-first-audit). It gives the facts behind the requirements R31 to R49. It is
**not** the complete report of section 15 of the brief: solutions, before-and-after code and the plan belong to the design, and the parts named in
[Coverage](#coverage) are still to be read. Paths without a root are in `examples/BookingSystem`.

## Assessment

- **Domain, queries, events and hosts are good.** The rules are in the domain, reads go through `authorizer.For<T>().Query(…)`, handlers compose with `BindAsync`,
  and domain events are kept apart from integration events. Most of this code could be shown to a reader as it is.
- **The new write path is not.** It came with `reservation-writes` and `management-writes`. It works, and its tests cover difficult cases, but it is built
  *around* NEvo: a second authorization, a second audit, a second translation of errors, a service locator and unwrapped results. The two helpers the owner
  criticises are its visible part.
- **The other examples** have fewer findings, some of them older than this Specification.
- **The rules were there.** `development.coding-conventions` already forbids most of what the write path does (A20).

## Why ReservationAccess exists

One request to `POST /api/reservations/cancel`, followed through the code:

| Step | Where | Permission | Reservation |
|---|---|---|---|
| 1 | `UserOperationRoutes.cs:23` reads the body itself and checks the form of the identity | | |
| 2 | `ReservationAccess.ReservationAsync` asks for the grant, then reads the reservation through an authorized query, only to learn the hotel | asked 2 times | read |
| 3 | `OperationRunner.cs:27` looks for a record, and asks for the permission again with the delegate when there is no hotel | asked again for a replay without the entity | |
| 4 | `OperationRunner.cs:49` commits the record in a scope of its own | | |
| 5 | The runner opens the transaction, locks the record and dispatches the command | | |
| 6 | `PermissionEnforcementMiddleware` (handler stage 200) asks for the grant because of `[RequirePermission<ManageReservations>]` | asked | |
| 7 | The handler loads the reservation through an authorized query | asked | read again |

- **The need is real.** The owner decided that a request without a right leaves no record and learns nothing from one (N1, N2, I7). A replay must be answered
  also when the entity is gone.
- **The reason for the helper is the place of the runner.** It stands at the endpoint, *before* the pipeline. The pipeline authorizes, audits and translates
  errors, so in front of it nothing of that has happened yet. Each module therefore does it by hand and hands over the result as a tuple with a delegate.
- **What was repeated by hand grew with the second module.** `RoomManagementAccess` also writes the audit record of a refusal, because a request refused in
  front of the pipeline never reaches `[Audited]`.
- **NEvo could have done part of it already.** `ReservationsBindings` binds `ReserveRoom` to its hotel. The pipeline uses that binding. The helper does not: it
  has a type of its own, `ReservationScope`, for the same question.
- **The design is the cause, not the implementer.** It placed the runner at the endpoint ([D-1](decisions.md#d-1-record-of-operations)) and rejected the pipeline in
  one line. The [API draft](api-draft.md) shows `(access, command, ct) => access.ReservationAsync(…)` and does not say that `access` is the
  `IServiceProvider` and the result a tuple with a delegate. So the owner approved a form whose cost was not visible.

**Order of the pipeline today**, which the design has to start from: message stages 100 context, 200 observability, 300 authorization context, 400 retry,
500 transaction, 600 inbox, 700 custom; then for each handler 100 observability, 150 audit, 200 permission, 300 transaction, 400 inbox, 500 resilience,
600 custom. The permission is enforced for the handler, so *after* the transaction of the message was opened. NEvo has an inbox at both levels, but it knows
only the id of a message.

## Findings

**Class** is from section 15 of the brief: *defect*, *architecture*, *usage* (NEvo is used wrongly), *framework* (NEvo or how its modules fit together),
*complexity*, *readability*, *inconsistent*, *guidance*. **Where** says where the cause is seen today. What the code does is confirmed for every finding.
The cause in NEvo and the solution are **not** decided: the design validates them first. "Open" marks the findings that need more than that, see
[What the design has to establish](#what-the-design-has-to-establish). The length of a method or the number of its dependencies is a hint, never a finding.

### Execution of an operation

| Id | Finding | Places | Class, severity | Where |
|---|---|---|---|---|
| A1 | Two static helpers authorize and look up the hotel in front of the pipeline. They are extensions of `IServiceProvider`, return a tuple with a delegate that captures the container, use `null` and `Guid.Empty` as signs, and throw what `Either` carries | `NEvo.Booking.Reservations/ReservationAccess.cs:7-33`, `NEvo.Booking.RoomManagement/RoomManagementAccess.cs:7-83` | architecture, high | the flow; which part of NEvo or of the example has to change is open |
| A2 | The public `MapUserOperation` takes `Func<IServiceProvider, T, CancellationToken, Task<(Guid? Hotel, Func<Guid, CancellationToken, Task<bool>> Allowed)>>`. Every one of 11 routes repeats a lambda for it | `NEvo.Booking.Operations.Api/UserOperationRoutes.cs:16-19`; `ReservationRoutes.cs:24-33`; `RoomRoutes.cs:21-33` | complexity, high | follows from A1 |
| A3 | Refusals are audited by hand in RoomManagement. The operation names are written twice, in `[Audited("rooms.change")]` and in the route, and nothing keeps them equal | `RoomManagementAccess.cs:72-77`, `RoomRoutes.cs:24-33` | framework, high | the flow: a request refused in front of the pipeline never reaches its audit. The solution is open |
| A4 | The runner mixes responsibilities and has hidden contracts. It decides a permission through a delegate of the module, learns the version from a side effect of the handler, and tells the endpoint the kind of a refusal by the type of an exception, one of them `ArgumentOutOfRangeException` as a sign for "400". Much of the rest is needed for the guarantees ([responsibilities](#a4-what-the-runner-does)) | `NEvo.Booking.Operations/OperationRunner.cs:20-113` | architecture, high | open: which part belongs to it |
| A5 | The form of the identity is checked in two places, and its time is computed twice with the same formula | `UserOperationRoutes.cs:79-90`, `OperationRunner.cs:33-35` | complexity, medium | application |
| A6 | The caller is turned into a key in two different ways, once as JSON and once with a `BinaryWriter` | `OperationRunner.cs:25`, `ReservationCommands.cs:160-174` | inconsistent, medium | application |
| A7 | The version an operation made travels through a scoped object that changes (`CurrentOperation.Made`). The contract is implicit: a handler that forgets to report answers `version: null`, and nothing notices it. Handlers also derive the hold from caller and operation and compare versions as text | `ReservationCommands.cs:40-150`, `RoomCommands.cs:29-81`, `HotelCommands.cs:25-62` | architecture, high | open: a command in NEvo returns `Unit`, so today no explicit result is possible |
| A8 | "Load with the seen version, save, turn a lost race into a refusal" exists three times, and a fourth time by hand in `DeleteHotelHandler`. One code, `"concurrency-conflict"`, stands for two situations that the example tells apart by the type of an exception. It is a literal next to the constant `ConcurrencyConflictException.Code`. Two comments still say that NEvo answers the conflict, above code that no longer lets it | `ReservationPersistence.cs:14-45`, `RoomCommands.cs:83-116`, `HotelCommands.cs:64-119` | architecture, medium | open: NEvo supports a lost race, but not a version sent by a client |
| A24 | An attempt to change an unknown or hidden room or hotel leaves no audit record any more. Before the write path the request reached the `[Audited]` handler, which returned "not found", and NEvo wrote a failed record. Now it is refused in front of the pipeline, and the helper writes a record only for a missing permission. The approved rule was that a first request writes the same records as before. Found by reading, without a run | `RoomManagementAccess.cs:23-60`, `OperationRunner.cs:28-30`; before: the handlers at the commit before `412cfb0f` | defect, medium | the flow, with A1 and A3 |

### Errors and HTTP

| Id | Finding | Places | Class, severity | Where |
|---|---|---|---|---|
| A9 | The translation of errors to HTTP exists twice. `ToHttpResult` in NEvo is internal, so Booking has eight `catch` blocks with its own codes and `nevoOutcome` | `src/NEvo.Messaging.Web/RoutesExtensions.cs:131-148`, `UserOperationRoutes.cs:24-97` | framework, high | NEvo |
| A10 | A query without parameters cannot use `MapQueryEndpoint`. Three routes throw the error instead, so a refusal becomes 500. It is a [known issue](../../../docs/project/known-issues.md) that nobody had to solve | `ReservationRoutes.cs:16-18`, `RoomRoutes.cs:18-20`, `AvailabilityRoutes.cs:18-20` | defect, medium | NEvo |
| A11 | The profile endpoint unwraps two results by throwing, inside a loop | `NEvo.Booking.Identity.Api/OwnProfile.cs:34-35` | usage, medium | application, with A9 |
| A12 | EventSourcing: a document that does not exist is answered with 500. `DocumentNotFoundException` is a plain `Exception`, and the walkthrough and the user guide teach it that way, although `ResourceNotFoundException` exists | `examples/EventSourcing/…/Domain/DocumentQueries.cs:16`, its `WALKTHROUGH.md:159-168`, `docs/usage/event-sourcing.md:432` | defect, medium | application and documents |

### Dependencies and composition

| Id | Finding | Places | Class, severity | Where |
|---|---|---|---|---|
| A13 | Both setups at the start of a host pass the container through their methods, because the work needs two or three services and `IAuditedExecutor.ExecuteAsync<TService, T>` resolves one | `IdentitySetup.cs:78-145`, `examples/IamConsole/…/ExampleSetup.cs:24-71` | usage, medium | application: `TService` can be a class with these services in its constructor. Concepts does that already. No change of NEvo is proposed |
| A14 | A nested class creates its token strategy lazily from the container, because NEvo's client factory would wait for itself. Also a known issue | `NEvo.Booking.ServiceHosting/ServiceCalls.cs:60-89` | framework, medium | NEvo |
| A15 | "What may I do" exists three times with about 40 lines, and in a fourth form in `OwnProfile`. The step from the own grants to "all hotels or these hotels" is the same in all three. The permissions, the names and the public contract are of the module | `MyReservationRights.cs`, `MyRoomRights.cs`, `MyAvailabilityRights.cs`, `OwnProfile.cs` | complexity, medium | open: whether the common step deserves a shared place |
| A16 | Examples lean on each other. The host of the IAM console compiles four files out of Booking by link, and the EventSourcing example references `NEvo.Booking.ServiceDefaults` | `NEvo.IamConsole.Host.csproj:19-24`, `NEvo.EventSourcingExample.Documents.Api.csproj:25` | architecture, medium | application |
| A17 | `IamDatabase.Additionally` is a property of production code that only a test uses: it turns off the warning of EF Core about many service providers, because one test process starts many hosts. It is no means to inspect a configuration | `NEvo.Booking.Monolith/Iam/IamDatabase.cs:15-24`, `tests/NEvo.Booking.Tests/Monolith/MonolithSystem.cs:126` | complexity, low | application and tests. NEvo.Iam refuses later changes of its options on purpose, and that protection stays |

### Structure, documents and remains

| Id | Finding | Places | Class, severity | Where |
|---|---|---|---|---|
| A18 | The backend modules are cut by technical kind: `ReservationCommands.cs`, `RoomCommands.cs`, `MaintenanceCommands.cs`, `Permissions.cs`, `Failures.cs`. Five operations and their helpers share one file of 199 lines. R2 asks for slices in the front end only | the three module projects | architecture, medium | application and guidance |
| A19 | Concepts shows code that does nothing: two "placeholder" statements that discard their result, and a fold over tasks where a loop would be clear. It has an `IAuditLog` of its own next to the one of NEvo, and refers to `DEC-21`, a number of an archived Specification, and to "internal code" | `DirectTransactionalExecution.cs:26,39`, `NestedExecution.cs:32,41`, `ConfigurationAudit.cs:190-194` | readability, medium | application |
| A20 | **A failure of the process, in three stages.** *Design*: the approved draft hid the cost, with a parameter `access` that is never explained and a delegate without a name. The instructions of the designer already ask for existing solutions first and for the value of an abstraction. *Implementation*: the conventions forbid throwing in a method that returns `Either` and nullable or default values as signs, and the code does both. *Review*: the part of Reservations passed. The instructions of the reviewer name coupling, but no question about the need for an abstraction, a service locator or unwrapping. For C# nothing describes slices or when an abstraction is justified; for React such a list exists | [API draft](api-draft.md), `docs/development/coding-conventions.md:28-75`, `.nevo/agents/instructions/{solution-designer,implementer,reviewer}.md`, `docs/development/react-code.md` | guidance, high | process: rules that existed were not enforced. More text alone does not repair it (R45, R49) |
| A21 | Tests of the write path put many behaviours into one method without separate parts. `Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation` checks form, rights, records, replay, audit and reuse of three operations. The same scenarios are written once for reservations, rooms and hotels. That these tests read the table of operations is **no** finding: they prove explicit guarantees, such as no record without a right, exactly one record, and expiry | `tests/NEvo.Booking.Tests/Scenarios/{Reservation,Room,Hotel}Operations.cs`, `…OperationSqlTests.cs` | readability, medium | tests |
| A22 | The tests of EventSourcing are not named by the rule with three parts. The testing strategy exempts older tests, but the brief asks for one naming in all examples | `tests/NEvo.EventSourcingExample.Tests`, `docs/development/testing-strategy.md:172-178` | inconsistent, low | tests and guidance |
| A23 | Remains of a template: commented code for exporters that are not used, and an old TODO | `NEvo.Booking.ServiceDefaults/Extensions.cs:66,88-94,110-111` | readability, low | application |

### A4: what the runner does

| Responsibility | Needed for | Where it could be questioned |
|---|---|---|
| Key of the caller, age of the identity, fingerprint of the contents | N2 | The caller key and the time are computed elsewhere too (A5, A6) |
| Permission for a replay when the entity is gone | N1, N2 | It judges with a delegate of the module, not with the authorization of NEvo |
| Record accepted and committed before the work; the loser of a race on the insert | one effect, recovery after a stopped host | Needed in some form. The transaction is its own |
| Lock on the record, dispatch, outcome in the transaction of the work | one effect at two hosts | Needed in some form |
| Version that was made | R14 | Read from `CurrentOperation` (A7) |
| Refusal recorded after the rollback, in a clean scope with a limit of 5 seconds | N2: a refusal is final for its identity | Needed in some form, a third transaction |
| Kinds of failure told by types of exceptions, `DbException` turned into `TimeoutException` | the answers of N1 | A hidden contract with the endpoint (A9) |

So a durable record, one effect and a remembered refusal follow from approved guarantees. Whether that takes three transactions and a lock of its own is open.
The coupling to the authorization, the handler and HTTP does not follow from them.

### What the design has to establish

Nothing in this table is decided. For each row the design compares at least two real alternatives, "change nothing in NEvo" among them where it is possible.

| Finding | What is known | What has to be established |
|---|---|---|
| A1, A3, A4, A24 | The pipeline opens its transaction before it enforces the permission of the handler. The runner needs a permission before the record, and a record before the transaction | One [coherent model](overview.md#requirements) (R36, R47), from the existing execution as a whole. A new middleware, stage, API for authorization or framework for idempotency is **not** assumed |
| A7 | `ICommandHandler` and `ICommandDispatcher` return `Either<Exception, Unit>`. Only queries carry a result, and the inbox leaves out messages with a result | Whether an operation can return an explicit, typed result, and what that means for the dispatcher, the inbox, remote dispatch and present users. Another ambient context is no solution |
| A8 | **Lost race at the store:** supported. `DbUpdateConcurrencyException` becomes `ConcurrencyConflictException`, the audit knows it, HTTP answers 409, and a retry can be switched on (off by default). Event sourcing has the same for a stream. **Version sent by a client:** not supported. Such a refusal must never be retried, and it is judged before the business rules (R11). IAM has a revision too and deliberately does not expose it | Which support each of the two needs from NEvo, if any, how they stay distinct in type and code, and what IAM and event sourcing would use |
| A13 | `ITransactionalExecutor` documents `IServiceProvider` as one possible service, and a class of one's own is resolved in the same way | Only a trial: both setups with such a class. More generic parameters are not proposed |
| A15 | The common part is a pure mapping of grants to scopes; the rest is the contract of a module | Whether a reader gains more from one shared step or from three independent modules. `OwnProfile` and NEvo.Iam are compared |
| A17 | The need is one warning in tests; other tests turn it off in their own registration | Whether the test can do it without the property |
| Inbox | It knows the id of a message and, at the second level, its handler. It answers a repetition with success, registers in the transaction of the work, and leaves out messages that stay in the process | How far it can serve operations of a user, which need the caller, the contents, a remembered refusal, a result, an expiry and a permission asked again |

### To be examined

These are observations. They become findings only when the reason is known.

| Id | Observation |
|---|---|
| S1 | EventSourcing: creating, changing and reading a document need no sign-in at all, only approving does. The example may mean this, but it does not say so |
| S2 | EventSourcing: `Document.Create` and `Change` take a command of the messaging package into the domain. This is the convention of `NEvo.Ddd.EventSourcing`, but it differs from the domains of Booking |
| S3 | RoomManagement has its own `Refusal` and uses `Guid` for ids, while the other modules use `NEvo.Ddd`. A test requires it, to show a module without DDD. The reader should be told |
| S4 | The password of the development database is a constant in `NEvo.Booking.AppHost/Program.cs:17`, while the client secrets are generated. It is for a local container only |
| S5 | Paging (skip, take, at most 100, total) is written in five handlers |
| S6 | `GET /api/reservations` and `/overdue` are used by the walkthrough and the tests only. The overdue list loads all open reservations and pages in memory |
| S7 | Handlers are registered one by one in each module, 10 to 14 lines each. A forgotten one is noticed only when the message is sent |
| S8 | Each module declares its own `HotelScope`, and each service its own roles. This is probably right for independent modules |

## What must be preserved

The write path carries guarantees that were expensive to get. No simplification may lose one of them without the owner:

- the order of judging and the answers ([N1](behaviour.md#n1-the-order-in-which-a-request-is-judged), [N2](behaviour.md#n2-the-identity-of-an-operation)), and all [invariants](backend.md#invariants);
- no record and no hint for a request that is malformed or has no right;
- a permission that is asked again at a replay, because it may have been taken away;
- one effect for the same operation, also at two hosts, after a stopped host and after a rollback;
- the [audit records](behaviour.md#n10-what-the-audit-records), those of refusals included, and none for a replay that is answered from memory;
- the addresses, codes and answers that the front end and the demo script already use.

Which test holds which guarantee today is in [Design & contracts](backend.md#guarantees-and-their-tests).

## Coverage

The rest is read in the design step, **before** a solution is proposed to the owner:

| Area | Read in this pass | Still to do in the design |
|---|---|---|
| Booking: Operations, Reservations, RoomManagement, Availability with `.Api`, `.Domain`, `.Contracts` | complete | - |
| Paths between services | - | Outbox, inbox, retry, compensation and recovery, followed from the request to the last effect in both deployments |
| Booking: Hosting, ServiceHosting, Monolith, Identity, AppHost, ServiceDefaults, the `.Service` hosts | complete | - |
| Configuration and scripts | - | Settings files, Docker, Compose, `demo`, launch profiles, of all examples |
| Booking: `web` | by the front-end audit in [Research](research.md) | nothing new |
| Concepts, EventSourcing, host of the IAM console | complete | Their walkthroughs against the code |
| Tests of the examples | the write path, the names, a part of EventSourcing | All others, by the questions of section 11 of the brief |
| `src/`: execution of a message | order of the stages, authorization, audit, inbox, HTTP, the executors | Read as a whole with retry, recovery and the translation of errors, also for events and for work outside a message |
| `src/`: other consumers | `ToHttpResult` is used by `NEvo.Iam.Web`, and `ConcurrencyConflictException` by `NEvo.Iam` and event sourcing | For each API that may change: every user in `src`, `examples`, `tests` and the guides |
| Guidance | conventions, architecture overview, known issues, instructions of the reviewer and the designer | `docs/usage`, the reference of the packages, the instructions of the other agents |

Not run in this pass: builds and tests. No finding depends on a run. That a missing document is answered with 500 is stated in the example's own walkthrough.
