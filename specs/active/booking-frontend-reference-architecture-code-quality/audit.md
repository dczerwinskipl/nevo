# Audit of the examples

The report that section 15 of the [brief](audit-brief.md) asks for. The first pass was made on 2026-12-31 at commit `bf612d23` and accepted by the owner in principle. The second one, with the
design, completed the coverage, tried the causes in NEvo and added the solutions. Paths without a root are in `examples/BookingSystem`.

## Assessment

- **Domain, queries, events and hosts are good.** The rules are in the domain, reads go through `authorizer.For<T>().Query(…)`, handlers compose with `BindAsync`,
  and domain events are kept apart from integration events. Most of this code could be shown to a reader as it is.
- **The new write path is not.** It came with `reservation-writes` and `management-writes`. It works, and its tests cover difficult cases, but it is built
  *around* NEvo: a second authorization, a second audit, a second translation of errors, a service locator and unwrapped results. The two helpers the owner
  criticises are its visible part.
- **The other examples** have fewer findings, some of them older than this Specification.
- **The rules were there.** `development.coding-conventions` already forbids most of what the write path does (A20).
- **NEvo had real gaps.** A command could not return anything, a version of a client was unknown, a repeated request of a user was nobody's matter, and the translation of errors was hidden. The write path
  filled them by hand, once for each module.
- **Two guarantees did not hold.** No test showed that rooms and hotels survive a stopped host, because the test for it fails (A25). A late clean-up can free the days of a stored reservation (A28).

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
*complexity*, *readability*, *inconsistent*, *guidance*. **Where** says where the cause is seen today. What the code does is confirmed for every finding,
and the solution of each is in [Solutions](#solutions). "Open" in the last column is the state of the first pass; the answers are in
[What the design has established](#what-the-design-has-established). The length of a method or the number of its dependencies is a hint, never a finding.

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
| A25 | The test that is meant to show one effect for rooms and hotels at two hosts and after ended connections **fails**, in both deployments. It registers rooms in hotel A and then expects that hotel A can be deleted: `409 hotel.has-rooms`. It came with `412cfb0f` in this state. Found by running it on the unchanged code | `tests/NEvo.Booking.Tests/RoomManagementOperationSqlTests.cs:147` | defect of a test, medium: a guarantee without proof | tests |
| A27 | The version of an entity exists only for the store and the client, but the classes of the domain carry it, and each method that changes something has to maintain it | `Room.cs`, `Hotel.cs`, `Reservation.cs` in the `.Domain` projects | architecture, low | no support in NEvo |
| A28 | A `ReleaseHold` of a failed try that arrives late removes the hold of the repetition, because both have the same id. The reservation is stored and its days are free. And a hold with a known id counts as held without a look at its days. [D-5](decisions.md#d-5-a-hold-for-each-try) had accepted the first half. Shown by tests in the copy | `ReservationCommands.cs:160-174`, `NEvo.Booking.Availability.Domain/Room.cs`, `Hold` | defect, medium: needs a failed try and a delayed message between services | application |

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
| A26 | The console that NEvo publishes asks for `{prefix}/me`, and NEvo has no such endpoint. The page of the package tells each host to write it. The only one is in Booking, and `examples/IamConsole` takes its source file | `web/iam/admin/shared/profile.ts:16`, `docs/reference/packages/NEvo.Iam.AdminUi.md:48`, `NEvo.Booking.Identity.Api/OwnProfile.cs` | framework, medium | NEvo |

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

### To be examined

What the first pass had seen and not judged. The decisions are in [The observations](#the-observations).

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

## Solutions

What becomes of each finding. "Row" is the row of the [order of the work](backend.md#order-of-the-work). The guarantees to preserve are the same for all of A1 to A8, A24, A25 and A28:
[Guarantees and their tests](backend.md#guarantees-and-their-tests).

| Id | Solution | Where the change belongs | Test that shows it | Row |
|---|---|---|---|---|
| A1, A2 | Both helpers go without a successor. The hotel is in the command, and the pipeline judges it. The routes become one line. [Before and after](#before-and-after) | NEvo F5, Booking | the right for hotel A with an entity of hotel B, for every command; architecture test for `IServiceProvider` | 4, 6, 7 |
| A3, A24 | The refusal happens inside the pipeline, so `[Audited]` writes it. The name of an operation is written once | by A1 | one test with every row of N10 | 6, 7 |
| A4, A5 | The runner goes. Its parts are two steps of NEvo and a store; the permission, the version and HTTP are not among them. The form of the id is checked in one place | NEvo F5 | tests of the package for each outcome of N2 | 4 |
| A6 | One key for the caller, `Principal.ToKey()`, which NEvo has already. The derived id of a hold goes (D-5) | NEvo F5, Booking | T11, T11a | 4, 5 |
| A7 | The handler returns its result | NEvo F4 | the compiler; a replay gives the same bytes | 2, 6, 7 |
| A8 | `RequireVersion` for the version of the client, the store and the repetition of the host for a lost race. No `try` and no code as text in a handler | NEvo F6 | T1, T43, T49 | 3, 6, 7 |
| A9 | `ToHttpResult` is public; the translation of Booking goes | NEvo F7 | tests of the package for each kind of error | 2 |
| A10 | `MapQueryEndpoint` makes a query without parameters itself | NEvo F8 | T37, T38 | 2 |
| A11, A26 | `me` moves into NEvo, as a query with `Either` to the end | NEvo F10 | T37 for the profile; the console of the package against a host without code of its own | 11 |
| A12 | `DocumentNotFoundException` derives from `ResourceNotFoundException`; both documents say 404 | EventSourcing, documents | T39 | 12 |
| A13 | One class for each setup, with its services in the constructor, given to `ExecuteAsync<TService, T>` | the setups | the tests of an empty identity database | 12 |
| A14 | `AddClientCredentials`; the nested class goes | NEvo F9 | a host with the obvious registration sends its first message, which hangs today | 11 |
| A15 | Stays in the modules ([D-19](decisions.md#d-19-own-rights-stay-in-the-modules)) | – | – | – |
| A16 | `me` comes from NEvo. The host of the console gets a setup and a mail sender of its own, as small as it needs them. EventSourcing maps its own health check and drops the reference | the examples | a test on references: no example names another one | 11, 12 |
| A17 | **Dropped.** The tests need it: without it more than 100 of them fail in one process. One logger for all hosts was tried and does not help, and NEvo.Iam refuses later options on purpose. It is one line that says why it is there | – | – | – |
| A18 | One file for each operation, and the same folders in every module ([D-18](decisions.md#d-18-one-layout-for-every-example-module)) | Booking, guidance | the review looks for one operation of each module (AC44) | 6, 7, 12 |
| A19 | The placeholders do real work or go; a loop instead of the fold; the audit of NEvo instead of an `IAuditLog` of its own; no numbers of old Specifications, in the README too | Concepts | the tests of Concepts | 12 |
| A20 | [Questions with a yes or no](#guidance-that-can-be-checked) for design, implementation and review | guidance | the trial of AC47 and AC51 | 1 |
| A21 | One behaviour for each test, with three parts. One scenario for each guarantee, and a table of commands instead of three copies | tests | the list of AC48 | 6, 7 |
| A22 | Renamed by the rule; the exemption in the testing strategy goes for `examples` | tests, guidance | `TestNamingTests` covers this project too | 12 |
| A23 | The remains go | Booking | – | 12 |
| A25 | The test deletes a hotel without rooms; then it shows what it says | tests | itself; it passes in the trial | 7 |
| A27 | The version leaves the domain (D-3) | Booking, NEvo F6 | T1, T3 | 6, 7 |
| A28 | A hold for each try (D-5) | Booking | T46 to T48 | 5 |

### Before and after

The write path is shown completely in the [comparison](execution-comparison.md). One route of it, today and then:

```csharp
// today, with ReservationAccess (34 lines) and OperationRunner (126 lines) behind it
app.MapUserOperation<CancelReservation, ReservationsDbContext>("/api/reservations/cancel",
    (access, command, ct) => access.ReservationAsync(command.ReservationId, ct));
// then
app.MapCommandEndpoint<CancelReservation, SavedReservation>("/api/reservations/cancel").RequireAuthorization();
```

The setup of a host (A13):

```csharp
// before: the container travels through three methods
await audited.ExecuteAsync<IServiceProvider, Unit>("example.identity-setup", policy, async (inner, token) => { await work(inner, token); return Unit.Default; }, ct);
// after: a class that says what it needs, registered as scoped and resolved in the scope that the executor opened
internal sealed class FirstAdministrator(UserManager<IamUser> users, IAuditLog audit, IOptions<IdentitySetupOptions> options)
{
    public Task<Either<Exception, Unit>> CreateAsync(CancellationToken cancellationToken);
}
await audited.ExecuteAsync<FirstAdministrator, Unit>("example.identity-setup", policy, (first, token) => first.CreateAsync(token), ct);
```

A missing document (A12):

```csharp
public sealed class DocumentNotFoundException(Guid documentId) : ResourceNotFoundException($"Document '{documentId}' was not found.");
```

## What the design has established

The open points of the first pass, with their answers.

| Finding | Answer |
|---|---|
| A1, A3, A4, A24 | The order "record, then permission, then transaction" came from the runner, not from the guarantees. With the hotel in the command and the record in the transaction of the change, the order of the pipeline is right as it is. Two steps are new, because no existing one can remember an outcome for a caller |
| A7 | A command can return a result. The dispatcher, the audit and the transaction treat it as any command; the inbox leaves it out; it does not travel between hosts |
| A8 | A lost race needs nothing new. The version of a client is a check of three lines, and an error that no host repeats. IAM and event sourcing stay as they are |
| A13 | A class of one's own is enough |
| A15 | No shared place |
| A17 | The test cannot do without it |
| Inbox | It cannot serve operations of a user without becoming something else: it has no caller, contents, refusal, result or expiry, and it leaves out messages that stay in the process, which are all of them in the monolith |

## The observations

| Id | Decision |
|---|---|
| S1 | **Finding, low, guidance.** The walkthrough shows that creating needs no sign-in, but not that this is on purpose. It gets one sentence, and so does `Routes.cs` (row 12) |
| S2 | **Dropped.** It is the documented convention of `NEvo.Ddd.EventSourcing`: the command is what the aggregate decides on. The page about styles says why Booking does it differently |
| S3 | **Finding, low, guidance.** The README of Booking says that RoomManagement is a module without DDD on purpose, and which module shows what (row 12) |
| S4 | **Dropped.** The database runs in a container on the computer of the developer and has nobody's data. A generated password would not protect anything and would break the volume between two starts |
| S5 | **Dropped.** One line for each handler, `Math.Clamp`. A shared type would couple independent modules |
| S6 | **Finding, low, usage.** `GetOverdueReservations` loads every open reservation to give one page, and a reader copies that. The rule "overdue" becomes one expression in the domain, used by the method and by the query, with the times mapped so that both databases can compare them (row 12) |
| S7 | **Finding, low, defect that can happen.** NEvo gets no scanning. A test of each module compares the handlers in its assembly with the registered ones (rows 6, 7, 12) |
| S8 | **Dropped.** Modules that share a scope type cannot be moved alone. The one of a module is three lines |

That Reservations has no audit is a decision of the example and not a finding. Its README says so, because the other two modules have one.

## One recommended way for each topic

Section 12 of the brief (AC46). The guides name these ways, and each difference has its reason.

| Topic | Recommended | Difference that stays, and why |
|---|---|---|
| Authorization | `[RequirePermission]` on the message and a binding of its scope; queries through `authorizer.For<T>().Query(…)` | Maintenance asks `IAuthorizer` in the handler, because its command names a room and not a hotel, and no operation of a user is remembered there |
| Commands and queries | One endpoint method of NEvo for each; a command returns what its caller needs | EventSourcing uses methods of the aggregate instead of handlers: that is what it shows |
| Errors | `Either` to the border, with the exceptions of NEvo for "refused", "not found", "outdated" | The start of a host throws: nobody could handle the refusal |
| Dependencies | Constructor. `IServiceProvider` only where a host is composed or a scope is opened | – |
| Persistence | `DbContext` in the handler, `AddTransactionalDbContext`, no repository | Event sourcing has a store of its own |
| Concurrency | `HasVersion` for what a user sees; a counter on the aggregate where a child must raise it | Event sourcing: the expected version of the stream |
| Domain | An aggregate where rules deserve it (Availability, Reservations); a plain entity where not (RoomManagement) | On purpose, one of each |
| Events | Domain events inside, integration events by a mapping | – |
| Validation | The form by ASP.NET, the rule by the domain | – |
| Configuration | Options bound at the start | – |
| Tests | What, When, Expected; three parts; through the API of the host | Rules of a domain are tested on the class |

## Guidance that can be checked

Questions with a yes or no (R45, R49). A "no" without a written reason stops the approval. They go into `development.coding-conventions` as rules with an example, and into the instructions of the
three roles as this list.

| # | Question | Design | Implementation | Review |
|---|---|---|---|---|
| 1 | Is every type, parameter and return value in the draft shown with its real type? | x | | x |
| 2 | Can a reader see from the code of the consumer everything that a consumer has to write? | x | | x |
| 3 | Is there a table that says how the pipeline of NEvo and its packages solve this today, and why that is not enough? | x | | x |
| 4 | Are there two real alternatives, one of them without anything new? | x | | x |
| 5 | Does each new type or helper have a purpose that can be said in one sentence without naming its caller? | x | x | x |
| 6 | Does the code in front of the pipeline only read the request? No permission, audit, transaction or translation of errors there | x | x | x |
| 7 | Is every dependency in a constructor or a parameter, and `IServiceProvider` only where a host is composed or a scope opened? | | x | x |
| 8 | Does every expected failure stay an `Either` until the endpoint? No `throw`, no `null`, no empty id for it | | x | x |
| 9 | Does a handler return what it made, instead of telling it through another object? | x | x | x |
| 10 | Are two situations that need different answers two types, and is no code compared as text? | | x | x |
| 11 | Is the domain free of ids and versions that exist only for repetition or storage? | x | x | x |
| 12 | Is an operation in one place that has its name? | | x | x |
| 13 | Does each test check one behaviour, and did somebody see it fail? | | x | x |

Two questions came with the [layout of a module](decisions.md#d-18-one-layout-for-every-example-module) on 2027-01-01. They stand at the end, so the numbers above stay valid:

| # | Question | Design | Implementation | Review |
|---|---|---|---|---|
| 14 | Does every part of a module stand in the folder that has its name, with its namespace? | x | x | x |
| 15 | Does the domain hold every business rule without loading, saving or calling another module, and does the handler only put the steps in order? | x | x | x |

**Automated** (by types and references, in `ModuleReferenceTests` and next to it): 7 for constructors and methods of modules and endpoints; handlers that are not registered (S7); references between examples (A16); the place of permissions, and what the domain references (14, 15 in part).
**Not automated**, because a tool would have to understand the intention: all others. Counting lines or parameters is deliberately not among them.

**Tried on paper** with the old [draft](decisions.md#d-1-record-of-operations) `(access, command, ct) => access.ReservationAsync(command.ReservationId, ct)` and the present write path:

| Question | What it finds |
|---|---|
| 1 | `access` has no type in the draft; the return value is not shown. In the code it is a tuple with a delegate (A1, A2) |
| 2 | The body of `ReservationAsync` is missing, and with it the second permission check (A1) |
| 3, 4 | The pipeline is rejected in one line, without a table (A20) |
| 5 | "Finds the hotel as the caller may see it, and says how to ask for the permission again": not one purpose (A1, A4) |
| 6 | Permission, audit and errors are in front of the pipeline (A1, A3, A9) |
| 7, 8 | `IServiceProvider` as a parameter; `null` and `Guid.Empty` as signs; `throw` (A1, A4) |
| 9, 10 | `CurrentOperation.Made`; two meanings of `"concurrency-conflict"` (A7, A8) |

A5 and A6, the same formula and the same key written twice, are found by none of the questions but by reading. That is stated here rather than covered by a vague question. The Task of row 1
repeats the trial with an agent that does not know the result.

## Coverage

| Area | Result |
|---|---|
| Booking: all projects, with `.Api`, `.Domain`, `.Contracts`, hosts, AppHost, ServiceDefaults | complete |
| Paths between services: outbox, inbox, retry, compensation, recovery | followed from the request to the last effect in both deployments. Every handler of `Availability` can be repeated without harm; the clean-up after a hold is A28; the second try of a confirmation uses the same message on purpose |
| Configuration and scripts of all examples: settings, launch profiles, Docker, Compose, AppHost, `demo` | read; they fit together. Only S4 was found |
| Booking: `web` | by the front-end audit in [Research](research.md) |
| Concepts, EventSourcing, host of the IAM console | complete, with their walkthroughs. The one of EventSourcing teaches the 500 of A12. The files that all these documents name exist |
| Tests of the examples | all read by the questions of section 11 of the brief: A21, A22, A25 |
| `src/`: execution of a message, with retry, recovery, events and work outside a message | complete, and tried with the copy |
| `src/`: other consumers of each API that changes | `ICommandDispatcher`: one class for tests. `ToHttpResult`: `NEvo.Iam.Web`. `ConcurrencyConflictException`: `NEvo.Iam`, event sourcing, the audit; none looks at the exact type in a way that the derived one changes. `MapNevoIamIdentity`: the two identity hosts and the monolith |
| Guidance: conventions, architecture, known issues, `docs/usage`, reference of the packages, instructions of all roles | complete |

**Run in the second pass:** the tests of Booking on the unchanged code where a finding depends on them (A25, times of the failure tests), and the trials in a copy of the repository
([list](execution-comparison.md#what-was-tried)). The front end was not run; nothing of it changed.
