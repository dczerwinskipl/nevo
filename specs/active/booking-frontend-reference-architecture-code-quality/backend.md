# Design & contracts

What the contracts must guarantee, all addresses, the changes of the framework, and how the backend is built. Why it is built this way is in
[Decisions](decisions.md), the public API in the [draft](api-draft.md), the browser in [Front-end architecture](architecture.md).

## Package ownership & contracts

### Convention for addresses

The recommended convention for a NEvo application. It is documentation and an example, not a restriction of the framework.

1. A business API is at `/api/<module>/<resource-or-operation>`.
2. The module name is the business capability. It is not the name of a service, a project or a controller, and not one of the resources it manages.
   Correct meaning comes before a short address.
3. A segment is left out when the module name already names the resource: `/api/reservations/confirm`, not `/api/reservations/reservations/confirm`.
4. The addresses are the same in the modular monolith and in the services. A reverse proxy routes by the module prefix alone.
5. Swagger is at `/api/swagger`, in Development only. The management API of IAM is at `/api/iam`.
6. Infrastructure (`/health`, `/alive`), the protocol of OAuth and OpenID Connect, and pages for signing in are outside `/api`.
7. Messages between hosts go to `/internal/messages/dispatch`: one endpoint per host that takes part, however many modules it has. It belongs to the host,
   not to a module, and is never published by a proxy or gateway.

### Endpoint mapping

**Status: approved by the owner on 2026-12-31**, and built by the Task `routes`; "Today" is the state before it. The paths are the same in both deployments. "Host" is the service that answers in the services
deployment; in the monolith it is always the monolith, unless the table says otherwise. The old paths are removed at once, without a transition.

**Room management** (host: RoomManagement service)

| Method and new path | Today |
|---|---|
| `GET /api/room-management/rooms` | `GET /api/rooms` |
| `POST /api/room-management/rooms` | `POST /api/rooms` |
| `POST /api/room-management/rooms/change` | `POST /api/rooms/change` |
| `POST /api/room-management/rooms/deactivate` | `POST /api/rooms/deactivate` |
| `GET /api/room-management/hotels` | `GET /api/hotels` |
| `POST /api/room-management/hotels` | `POST /api/hotels` |
| `POST /api/room-management/hotels/rename` | `POST /api/hotels/rename` |
| `POST /api/room-management/hotels/delete` | `POST /api/hotels/delete` |
| `GET /api/room-management/my-rights` | `GET /api/rooms/my-rights` |

**Availability** (host: Availability service)

| Method and new path | Today |
|---|---|
| `GET /api/availability/free-rooms` | the same |
| `GET /api/availability/my-rights` | the same |
| `POST /api/availability/maintenance` | `POST /api/maintenance` |
| `POST /api/availability/maintenance/change` | `POST /api/maintenance/change` |
| `POST /api/availability/maintenance/complete` | `POST /api/maintenance/complete` |
| `POST /api/availability/maintenance/cancel` | `POST /api/maintenance/cancel` |

**Reservations** (host: Reservations service)

| Method and new path | Today |
|---|---|
| `GET /api/reservations` | the same |
| `GET /api/reservations/{reservationId}` | the same |
| `GET /api/reservations/overdue` | the same |
| `GET /api/reservations/find` | the same |
| `GET /api/reservations/my-rights` | the same |
| `POST /api/reservations` | the same |
| `POST /api/reservations/confirm` | the same |
| `POST /api/reservations/cancel` | the same |
| `POST /api/reservations/change-period` | the same |
| `POST /api/reservations/withdraw-change` | the same |
| `POST /api/reservations/reserve-again` | **new** |

**IAM management** (host: the identity host for both deployments, and also the monolith for its embedded IAM)

| Method and new path | Today | Where |
|---|---|---|
| `GET /api/iam/catalog`, `/roles`, `/access`, `/audit` | `/iam/…` | both |
| `POST /api/iam/roles`, `/roles/permissions` | `/iam/…` | both |
| `POST /api/iam/role-template-proposals/apply`, `/role-template-proposals/dismiss` | `/iam/…` | both |
| `POST /api/iam/assignments`, `/assignments/revoke`, `/grants`, `/grants/revoke` | `/iam/…` | both |
| `/api/iam/accounts` and everything under it | `/iam/accounts…` | identity host |
| `/api/iam/clients` and everything under it | `/iam/clients…` | identity host |
| `GET /api/iam/me` | `/iam/me` | identity host |

The prefix moves as a whole, so every path below it keeps its name. IAM calls its users **accounts**. The address `/api/iam/users` from the owner's
example would rename a public endpoint of the framework, and this Specification does not do that.

**Not a business API**

| Path | Today | Where |
|---|---|---|
| `POST /internal/messages/dispatch` | `POST /api/messages/dispatch` | RoomManagement and Availability services. Not the Reservations service, because no service calls it, and not the monolith |
| `/api/swagger`, `/api/swagger/v1/swagger.json`, `/api/swagger/oauth2-redirect.html` | `/`, `/swagger/v1/swagger.json`, `/oauth2-redirect.html`, in every environment | The monolith and the three services, **in Development only** |
| `/health`, `/alive` | the same | every host |
| `/connect/*`, `/.well-known/*`, `/Account/*`, `/_nevo/login*` | the same | identity host |
| `/`, `/reservations…`, `/rooms…`, `/hotels…`, `/callback`, `/signed-out`, `/config.json` and the files of the UI | the same, on port 7209 only | the web host of the services, and the monolith |

**What answers when nothing fits**

| Path | Answer |
|---|---|
| Unknown path under `/api` or `/internal`, in the monolith and at the web host of the services | 404, never the page of the UI |
| `/internal/…` at the web host of the services | 404, never forwarded |
| `/iam/…` in the monolith | 404, because the prefix moved |
| Any other unknown path where the UI is | the page of the UI, which shows its own "not found" |
| Root of a service in Development | leads to `/api/swagger` |

**Routing in the services.** nginx and the proxy of Vite have one rule for each module: `/api/room-management`, `/api/availability`, `/api/reservations`.
Everything else below `/api` stays 404, Swagger of the services included: it is opened at the port of the service, as today.

### Messages between hosts

- The dispatch endpoint keeps its protection: only another service has the permission for it, and the ports of the services are not published by the
  gateway. On a developer's machine these ports are open on `localhost` only, as today.
- The standalone monolith does not register the endpoint. Its modules talk in the process.
- A host with several modules that also receives messages (a hybrid deployment) can switch the endpoint on explicitly. It is one call in the start of
  the host. The documentation shows it, and a test starts such a host.
- Sender and receiver in Booking both use the default of the framework (F1), so the path is written nowhere in the example.

### Framework changes

**Status: F1 and F2 approved by the owner on 2026-12-31.** What they add to the public API is in the [draft](api-draft.md).

| Id | Package | Change | Compatibility |
|---|---|---|---|
| F1 | `NEvo.Messaging.Web` | The default path of dispatch becomes `/internal/messages/dispatch`, for the receiver **and** the sender. Today the receiver has the default prefix `/api/messages`. | **Breaking** for an application whose receiver uses the default. An explicit path stays possible and unchanged on both sides. |
| F2 | `NEvo.Iam.AdminUi` | `AdminUiOptions` gets one optional property for the base path of the management API, with the default `/iam`. `config.json` of the console contains it. | Compatible. Without the property, and with a `config.json` that lacks it, the console uses `/iam`. |
| F3 | `NEvo.Iam.Web`, `NEvo.Iam.Identity` | None. `MapNevoIam` and `MapNevoIamIdentity` already take a prefix. The default `/iam` stays. | – |

**F1, sender and receiver.** Today only the receiver has a default. A sender writes the whole address by hand into `BaseAddress`, for example
`https://host/api/messages/`, so both sides agree only through the documentation. From now on:

- There is one public definition of the default path. The receiver uses it when no prefix is given.
- A sender that names only the host can use the same default without writing the path, with `MessagesEndpoint.AddressAt`.
- `BaseAddress` keeps its meaning: an address that somebody has configured is used exactly as it is. It is never completed or replaced silently.
- An explicit prefix of the receiver keeps working.
- The endpoint still requires no authorization by itself, as today. The documentation says at the same place that it must be protected and not be published,
  and that a path under `/internal` is not a protection.

**F1, breaking change and upgrade.** While the paths of both sides differ, the receiver answers 404. The outbox counts that as "not reached" and keeps the
events for later. Commands and queries between the hosts fail in this time. The page of the package gets a section about the breaking change, with the
three ways:

| Way | Steps | Interruption |
|---|---|---|
| In steps | 1. The receiver takes the new version and maps the endpoint twice, at the old prefix explicitly and at the default, both with the same protection. 2. Every sender moves to the new address. 3. The receiver removes the old one | none |
| Together | Receiver and senders are changed in one release | commands and queries fail while the versions are mixed; events are delivered later |
| Not at all | The receiver names `/api/messages` explicitly | none; senders stay unchanged |

The way in steps is tested: one host with both paths takes messages at each of them. A receiver with an inbox handles a message that arrives at both only once. Booking changes both
sides together. The pull request and the commit are marked as breaking.

**F2 in the console.** The front end of the console joins the identity host and the base path in one place, where it makes its HTTP client. No endpoint
is written twice and no condition asks where the console runs. The same build is used by the embedded package and by the standalone console:

| Console | Where the base path comes from | Value |
|---|---|---|
| Embedded, `NEvo.Iam.AdminUi` | the option, in the `config.json` the package answers | default `/iam` |
| Standalone, `examples/IamConsole` | `config.json` of its web host | `/iam`, as today |
| Standalone, for the identity host of Booking | the same file, set when the container starts | `/api/iam` |

The profile endpoint `me` is part of the Booking identity project and is also used by the host of `examples/IamConsole`. It follows the prefix of the host
that maps it, so it is no longer written with a fixed `/iam`.

### Contracts of the modules

| Contract | Change |
|---|---|
| Every read with a reservation, room or hotel | Gives `version`. It is opaque: documented as text without meaning. |
| Confirm, cancel, change period, withdraw change; change and deactivate a room; rename and delete a hotel | Require `Version`. |
| Every command of a user on a reservation, a room or a hotel, creations included | Requires `OperationId`, by which a replay is recognised ([N2](behaviour.md#n2-the-identity-of-an-operation)): a UUID version 7, whose age can be told without the record. The answer says whether it was a replay, and the version the operation made. |
| Reserve again | `ReserveAgain(ReservationId, NewReservationId, Version, OperationId)`. The backend takes hotel, room and dates from the former one. Needs the right to manage reservations in that hotel, like today's two commands. |
| Commands and queries between modules (`HoldRoom`, `ConfirmClaim`, `GetRoomNames`, …) | No version of a user. They stay as they are, except where "Reserve again" needs it. |

Which module owns what does not change. Reservations owns "Reserve again". Availability alone decides whether a hold is valid.

## The execution of an operation is designed again

R36 and R47 reopen how an operation is carried out. What it does for a user and a caller stays. This section says what the design has to deliver, and
[How it is built](#how-it-is-built) says which part of the earlier design still counts.

### What the comparison has to show

At least two real alternatives, one of them with only what NEvo has today. Each one contains:

1. **The code of a consumer**, complete, for one change with a version, one creation and one deletion: registration, endpoint, command, handler, persistence, and one test. Every
   type exists or is defined in the proposal, with its signature and return type (R49).
2. **The paths**, step by step, each step with who does it, in which transaction and scope, what the caller can learn from it, and what the audit writes:

   | Path | In particular |
   |---|---|
   | First request, done | where authorization, memory, work and audit are committed |
   | First request, refused by a rule, by a conflict, or without the right | what is remembered and what is not |
   | Replay, done and refused | who authorizes it, and before what |
   | Replay after a deletion, and after the right was taken away | where the authorized scope comes from |
   | Two copies at the same moment at two hosts | who waits, and on what |
   | Host stops before, during and after the commit | how the next try learns the truth |
   | Work that asks another module, in the process and over the network | what remains after a failure |

3. **The nine [points of attention](overview.md#points-of-attention)**, one answer for each.
4. **What changes in NEvo**, if anything: the present users of it, compatibility, and why the existing parts are not enough.
5. **What becomes simpler, and what does not**, compared with the code of today.

An alternative that does not hold an [invariant](#invariants) or a [guarantee](#guarantees-and-their-tests) is not viable. The parts that are hard to foresee are
tried with throwaway code before one is recommended, as was done for [D-1](decisions.md#d-1-record-of-operations): simultaneous copies, a stopped host and an uncertain commit on SQL Server.

### Two kinds of concurrency

| | A race that was lost at the store | A version the client has seen |
|---|---|---|
| Question | Did somebody write this row while I was working? | Is this still what the user looked at? |
| Who knows it | The store, at the write | The user, before the request |
| Trying again by the host | can be right | never: the user has to look (R13) |
| Judged | at the write | before the business rules, and once more at the write (N1) |
| Answer in Booking | on another entity `operation.try-again`; on the own one it means the same as an outdated version | `concurrency-conflict` |
| In NEvo today | supported | not supported |

The design says how each is expressed in type and code, so that nobody has to tell them apart by the class of an exception (A8).

### The representative use case

The design proposes it (Q17). It is representative when it:

- changes something that exists, with a version the user has seen, and has a rule that can refuse;
- needs a permission that depends on the data, such as the hotel;
- must not be done twice, and is audited;
- stores its data and tells another module about it;
- answers a done, a repeated, a refused, a conflicting and a forbidden request as in [Answers](#answers).

It is judged as a whole: configuration, authorization, command, persistence, errors, idempotency and tests. For each the review names what the consumer had to write, what they had to know,
and whether NEvo or its documentation could have made it unnecessary. A second, simple command without idempotency shows that nobody pays for what they do not use.

## How it is built

This is the design approved before the audit. It describes the code of `reservation-writes` and `management-writes` as it is.

| Part | Status |
|---|---|
| [One operation of a user](#one-operation-of-a-user), [Permission before anything is recorded](#permission-before-anything-is-recorded), [Where the code is](#where-the-code-is) | **Open again.** Not to be built further. What they achieve stays: the order of N1, the outcomes of N2 |
| [Version](#version) | The random value in the entity stays (D-3). How a handler compares and reports it is open |
| [Hold identity](#hold-identity) | The rule stays: the same operation of the same caller gives the same hold. Where it is computed is open |
| [Reserve again](#reserve-again) | The business steps and their order stay. Their form follows the new design |
| [The UI in the monolith](#the-ui-in-the-monolith) | Stays; it is built |

### One operation of a user

```mermaid
sequenceDiagram
  participant UI
  participant R as Runner at the endpoint
  participant O as Record of operations
  participant H as Handler of the module
  UI->>R: command with OperationId, Version
  R->>R: readable? else 400
  R->>R: permission, and the hotel of the entity as the caller sees it, else 403 or 404
  R->>O: own transaction: accept (user, id, fingerprint)
  Note over R,O: other fingerprint: 409 operation.reused. Too old: 409 operation.expired. Done or refused: the recorded answer
  rect rgba(128,128,128,0.15)
    Note over R,H: one transaction
    R->>O: lock the row; an identical request waits here
    R->>H: dispatch the command
    H->>H: compare the version, rules, save, ask Availability
    R->>O: done, with the version that was made
  end
  alt refused for good
    R->>O: own transaction after the rollback: refused, with the code
  end
  R->>UI: the answer, always as the record has it
```

- **Lock.** The first statement of the transaction updates the row of the operation where it is still open. An identical request waits for this lock and then reads the final state. When a host stops, the database ends its transaction: the row
  is open again and nothing was done. No time limit and no lease is involved.
- **Refused for good** is only a `MessageRefusedException` of the module. Everything else leaves the row open, and the same operation can be tried again.
- Between services a lost race in Availability arrives as a refusal with the code `concurrency-conflict`. The module turns it into "try again" where it asks Availability, so both hosts answer the same.
- **A refusal is written where the row is still open.** When an identical request was done in between, its answer counts, because the answer is read from the row.
- Writing the refusal has a time limit of its own, 5 seconds, so that a caller who has gone does not prevent it. When it fails, the row stays open and the next try is judged anew. That is safe, because nothing was done.
- **Transactions.** The runner uses `ITransactionalExecutor` with closures. The command joins, so the audit records and events of the handlers are part of the same transaction, as today. A command dispatched without the runner works too, but is not remembered.

### Permission before anything is recorded

Each endpoint says how the hotel of its command is found: from the command for a creation, otherwise with the authorized query of the module, `authorizer.For<ManageReservations>().Query(db.Reservations)`. A hidden entity is not found by it. When nothing is found, the runner looks whether **this
user** has a record with this identity, and asks for the present permission in the recorded hotel. Only then it answers from the record; in every other case it is 404. This is what makes the replay of a deletion possible (N1, N5).

### Version

- `Reservation`, `Room` and `Hotel` get `Guid Version`, new at each real change, instead of the counter. It stays the concurrency token of EF. Reads give it as text without hyphens. `Room` of Availability keeps its counter: no user sees it.
- The handler loads the entity, compares the version, and only then asks the domain. A different one is the refusal `concurrency-conflict`, also for a command that would change nothing.
- A write that loses the race on **this** entity is turned into the same refusal by the save of the module. A lost race elsewhere, such as on the room in Availability, stays an error of another kind and is answered with `operation.try-again` ([D-6](decisions.md#d-6-two-meanings-of-a-lost-race)).

### Hold identity

For Reserve, Change period and Reserve again, use one internal function in Reservations to derive `HoldId` from the complete `(UserId, OperationId)` key accepted by the runner. Take the caller kind and id from the authenticated identity used for the record. Encode the fields in a fixed order with explicit boundaries, for example length-prefixed UTF-8 for each text field followed by the UUID in a fixed byte order. Map those bytes deterministically to the existing hold identifier type, consistently across hosts, restarts and retries. Do not use a process-local hash or the client UUID alone.

Pass the derived id when asking for the hold and retain it with the claim for subsequent confirmation, release and failure cleanup. Use the id already associated with a hold even when a different user confirms it. Keep the public `OperationId`, the operation table and Availability contracts unchanged. No new public abstraction or framework component is needed.

### Reserve again

A domain method of the former reservation decides whether it is possible, and makes the new one:

1. Compare the version. The former one must wait for its confirmation and have no proposed dates, else `reservation.not-waiting`; its first day must still be in the future, else the existing code.
2. The id of the new one must be free, else `reservation.already-made`.
3. Save both reservations with one `SaveChanges`.
4. Ask Availability to hold the room for the new one. Use the [derived hold id](#hold-identity) of this Reserve again operation.
5. Dispatch the domain event of the cancelled one. It comes after the hold in both hosts, so the same thing happens in the same order.
6. A failure from step 4 on releases the hold, as the other handlers do today.

When the former hold is still valid, Availability refuses with `room.not-available`. Nobody can use the command to make a hold longer.

### Where the code is

| Project | New or changed |
|---|---|
| `NEvo.Booking.Operations` (**new**) | `IUserOperation`, `IVersionedOperation`, `CurrentOperation`, the record and its mapping, the runner, the cleaning |
| `NEvo.Booking.Operations.Api` (**new**) | `MapUserOperation`: reading the request, the order of N1, the answers as problem documents |
| `NEvo.Booking.Reservations`, `NEvo.Booking.RoomManagement` | commands with the new fields, handlers, finding the hotel, the table in the own schema, one migration each |
| the `.Domain` projects | the version; `ReserveAgain` |
| the `.Api` projects | the new paths; `MapUserOperation` instead of `MapCommandEndpoint` for the commands of [B1](behaviour.md#b1-what-carries-a-version) |

Both new projects are part of the example, not packages. A module references `NEvo.Booking.Operations`, which has no web reference; `ModuleReferenceTests` gets this one name as an exception. Availability does not use them.

### The UI in the monolith

- The monolith serves a folder: `Ui:Path`, default `ui` next to the host, and `../web/dist` in the settings for Development. Publishing copies `web/dist` into `ui` when it exists.
- Requests are answered in this order: endpoints, files of the folder, 404 for everything else under `/api`, `/internal`, `/iam`, `/health` and `/alive`, and for the rest the page.
- `/config.json` gives the authority of the host's own sign-in scheme and the client `booking`. The page is sent with `no-cache`, and everything with `Content-Security-Policy: frame-ancestors 'self'`, as nginx does.
- Without the folder the host starts, logs once how to build the UI, and answers `/` with the same sentence.
- The identity host accepts `http://localhost:7210` for `booking`: `/callback` and `/signed-out`.
- In CI nothing is added. The job `web` builds the UI already, and the host tests use a folder with made-up files.

## Data and persistence

**The record of operations**, table `UserOperations` in the schema of the module. The table is the present form and open again; the list "What must hold" below is not.

| Column | Contents |
|---|---|
| `UserId`, `OperationId` | the key: kind and id of the caller, and the identity |
| `Fingerprint` | SHA-256 of the kind of command and all its fields, version included, but without the technical id and time of the message |
| `HotelId` | the scope that was authorized |
| `State`, `Code`, `Version` | `Open`, `Done` or `Refused`; the code of the refusal; the version that was made |
| `AcceptedAt`, `ExpiresAt` | `ExpiresAt` is 7 days after the later of the two times, the one of the identity and the acceptance; it has an index |

**Cleaning.** A hosted service of each module removes rows whose `ExpiresAt` is more than an hour ago: every hour, 500 at a time, each portion in its own transaction. Several instances can do it at once. An operation that is still running is never that old, because it was refused as too old before.

What must hold:

- The version belongs to the row of the entity and is checked in the same statement that writes it. An operation that would write nothing still has to be
  refused when its version is outdated.
- A hotel added again with an id used before gets versions that never equal the old ones. A counter that starts anew does not satisfy that.
- **The record of operations** holds the user, the identity, what is needed to tell the operation from another one (kind, entity, contents, version), the scope
  that was authorized, the outcome and the time it was accepted. It holds no more of the contents than the comparison and the answer need.
- That an identity was accepted, and what it stands for, stays recorded when the business transaction is rolled back. The outcome "done" is written in the
  transaction of the change: neither exists without the other.
- Two requests with the same identity are kept apart by the database, not by the memory of one host.
- An operation that a stopped host left as "still running" can be taken up again. Before that it is certain that the first try had no effect and is not
  running any more.
- Nothing is recorded for a request that cannot be read or is not authorized.
- Records are kept for 7 days, configurable, and always longer than the 24 hours of the UI. The cleaning removes them in small portions, does not disturb running
  commands, and may run in several instances at the same time. When the cleaning does not run, the behaviour stays correct.
- Each module keeps its data to itself. No module reads the record of another one.
- A migration of the database works with existing rows: they have a usable version afterwards.

## Invariants

| Id | Invariant |
|---|---|
| I1 | No change of a user on an existing entity is written with a version other than the present one. |
| I2 | One operation has at most one effect, however often, how late and at how many instances it arrives. |
| I3 | A creation never changes an entity that exists. |
| I4 | For "Reserve again", the new reservation exists if and only if the former one was cancelled by it. |
| I5 | A reservation that is stored had its hold accepted by Availability first. |
| I6 | A hold that no reservation knows ends by itself, at the latest after the time to confirm. |
| I7 | An answer about a version, a state or an earlier operation is given only to a user who may see the entity. |
| I8 | What an accepted identity stands for never changes while it is remembered, and an identity that is too old is never carried out. |
| I9 | Both deployments have the same addresses, codes and business results. |

## Errors and recovery

### Answers

In the order of [N1](behaviour.md#n1-the-order-in-which-a-request-is-judged).

| Case | Status | Code |
|---|---|---|
| Not signed in | 401 | – |
| No right | 403 | as today |
| Version or identity missing, or not in its form | 400 | `operation.malformed`; a body that cannot be read at all has no code |
| Entity unknown or hidden | 404 | `not-found` |
| Version outdated | 409 | `concurrency-conflict` |
| Two different operations on the same entity at the same moment | 409 for the later one | `concurrency-conflict` |
| Lost race on something else, such as the room in Availability | 503 | `operation.try-again`; today `concurrency-conflict` |
| Id of a creation is already used, and it is not a replay | as today | `reservation.already-made`, `room.already-registered`, `hotel.already-added` |
| Same identity with other contents | 409, never "done" | `operation.reused` |
| Identity too old | 409, never "done" | `operation.expired` |
| The same operation is still running | waits and gives the result of the first; after the time limit of the database 503 | `operation.try-again` |
| Failed for now, certainly without effect | as today for the failure | no code, which tells it from a refusal |
| Business rule | as today | the existing codes stay |
| Replay of an operation that was done or refused for good | as the first answer | the first code |

### Reserve again, when something fails

What each module holds after a failure. In Reservations it is always "both or nothing" (I4). "Ends by itself" is after at most the time to confirm, 15
minutes unless configured otherwise.

| Case | Reservations | Availability, services | Availability, monolith | What the user does |
|---|---|---|---|---|
| Outdated version | nothing | nothing was asked for | the same | looks and decides |
| Room taken, out of use or unknown | nothing | nothing new | the same | chooses another room or date |
| Availability cannot be reached | nothing | nothing new | cannot occur | tries again |
| Availability holds the room, its answer is lost | nothing | The hold is given up at once by the existing clean-up. If that fails too, it ends by itself | cannot occur | tries again |
| Failure after the hold, before the commit | nothing | the hold stays and ends by itself | everything is rolled back | tries again, which takes the hold over |
| The process stops after the hold | nothing | the hold stays and ends by itself | everything is rolled back | the same |
| The result of the commit is not known | both or nothing | with the reservation: its hold; without: ends by itself | the same as Reservations | tries again; the replay tells which |
| Done, the answer to the user is lost | both | the hold of the new one | the same | tries again; answered as done |
| Done, the event about the cancelled one arrives late | both | the former hold has ended already and does not block; the outbox delivers the event later | arrives with the commit | nothing |

- The new hold is for the id of the new reservation. The event about the former one removes only claims of the former one, so the order of both does
  not matter.
- **Consistent at once** is only Reservations. Availability follows, by the hold before and by the event after. The documentation says this and does not call
  the two atomic, except for the shared transaction of the monolith.
- Trying again takes over a hold that was left, because the full operation key gives the same hold id ([D-5](decisions.md#d-5-derive-the-hold-id-from-the-full-operation-key)). Only
  a **new** operation can find the room taken by it. The same holds for reserving and for changing the dates.
- V2 is decided by this table: each row has a test or a proof before the message is removed.

## Verification

| What | How |
|---|---|
| Versions, replays, order of checks | API tests for every command, in the monolith and the services, also without the right and with a broken rule |
| Hold identity (D-5, T11, I5) | In reservation-writes test Reserve and Change period first, then extend the same tests to Reserve again in reserve-again. Reproduce the raw UUID collision before the fix. In both deployments assert two actual holds for different reservations on disjoint days in the same room when two authorized users supply the same UUID. Check both periods are blocked. |
| Independent retries and cleanup | In services leave valid holds after rollback and retry each operation on another host. Each recovers only its own hold with no duplicate. In separate cases confirm one and release the other, reverse the users and check the confirmed days remain taken and only released days become free. Include failed-attempt cleanup. Test stable encoding across hosts and distinguish caller kinds and ambiguous field boundaries. |
| Record of operations | Every outcome of N2, a host that stops at each point, age and cleaning with a clock that is set, the replay of a deletion with recorded scope |
| Two operations at the same moment, the same one twice included | Tests on SQL Server, because SQLite allows one writer at a time |
| A host that stops | A test ends the database connection of a running operation from outside and sends the operation again |
| Audit | Each row of [N10](behaviour.md#n10-what-the-audit-records), a hidden and an unknown entity included |
| Refusals and unexpected failures | API tests for each endpoint of the [changed answers](behaviour.md#answers-of-the-api-that-change-with-the-audit), once with a refusal and once with a failure |
| Two kinds of concurrency | A test for each column of the [table](#two-kinds-of-concurrency), also with the repetition of lost races switched on |
| The UI in the monolith | A folder with made-up files: page, file, address of a panel, unknown addresses, `config.json`, headers; and without the folder |
| Each row of the failure table | Tests that stop or silence Availability, lose its answer, and fail before the commit |
| The mapping | A test that compares the paths of each host with a list, in Development and in Production. In Production there is no Swagger. The monolith has no `/internal` |
| The gateway | `/internal/…`, `/api/iam`, `/api/swagger` and unknown paths under `/api` give 404 at the web host of the services |
| Hybrid deployment | A test host with several modules, with dispatch switched on and off |
| Protection of dispatch | The existing tests, at the new path: a user and an unknown service are refused |
| F1 | Tests of the package: sender and receiver with the default, both with the same explicit path, a full `BaseAddress` as today, and a receiver with both paths |
| F2 | Tests of the package and of the console: default, a path of its own, and a `config.json` without the property. Both consoles use the same built files |
| Swagger | Signing in from `/api/swagger` works in each host in Development |
| Callers | A search finds no old path in the UI, the tests, the demo scripts, the proxies and the documentation |

### Guarantees and their tests

The start of the list of AC48. The right column names tests of today by their method; they are in `tests/NEvo.Booking.Tests`. "Three times" means once for reservations, rooms and
hotels. The design completes the list, and the last Task adds the test that holds the guarantee then.

| Guarantee | Scenarios | Held today by |
|---|---|---|
| Order of judging | T4, T5 | `ChangeRoom_NoOpAndStaleVersionWithBrokenRule_JudgesVersionBeforeBusinessRules`, `HotelChanges_NoOpAndStaleVersionWithBrokenRule_JudgesVersionBeforeBusinessRules`; for reservations a part of `Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation` |
| A replay has no effect and is judged by the present right; nothing is remembered without a right | T6, T8, T29 | `Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation`, three times |
| One effect at two hosts and after a stopped transaction | T28 | `Operations_OnTwoHosts_SurviveDuplicateRequestsAndKilledTransactions`, `RoomOperations_OnTwoHosts_SurviveDuplicateRequestsAndKilledTransactions` |
| Two different operations on one entity | T1 | `SimultaneousWrites_DifferentOperationsOnSameRoomAndHotel_ExactlyOneWins` |
| An identity never changes its meaning | T10 | `Operations_SameIdentityForDifferentKindOfOperation_RefusesAsReused`, `RoomOperations_SameIdentityForDifferentKindOfOperation_RefusesAsReused` |
| Users are independent | T11, T11a | `RoomOperations_OtherUserWithSameOperationId_IsIndependent`, `HotelOperations_OtherUserWithSameOperationId_IsIndependent`, `Hold_SameUuidForTwoUsers_KeepsIndependentPeriods` |
| A refusal is final for its identity | T26 | `Reserve_AfterTheRoomIsFree_ReplaysTheRefusal` |
| Too old is never carried out | T30, T31 | `Operations_AfterExpiry_AreNeverAppliedEvenAfterCleanup`, `RoomOperations_AfterExpiry_AreNeverAppliedEvenAfterCleanup`, `HotelOperations_AfterExpiry_AreNeverAppliedEvenAfterCleanup` |
| A deletion that is repeated | T3, T14 | `DeleteHotel_RecreatedWithSameId_OldTokensFailAndEarlierDeletionReplayLeavesNewHotelIntact` |
| A create never updates | T19 | `RegisterRoom_ChangedCreateWithSameRoomId_RefusesAndNeverUpdates`, `AddHotel_ChangedCreateWithSameHotelId_RefusesAndNeverUpdates` |
| Audit of a first request | T40, T41 | `Room_EveryChange_IsAuditedWithWhoMadeIt` for done, refused and denied. **No test** for an unknown or hidden entity, which is why A24 was not noticed |
| Audit of a replay | T41, T42 | A part of `Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation`. **No test** for a replay without the right |

## Documentation impact

| Document | Change |
|---|---|
| `development.react-code` | Stores of a step, one reader of an answer, drafts with only what was entered, rendering from the address. Nothing is removed or softened |
| `development.booking-frontend` | Folders, directions, how an operation is written, the panel adapter, the store; the parts about reading before sending and receivers go |
| `development.iam-frontend`, `development.nevo-ui`, `development.local-setup`, `development.testing-strategy` | Lint, the base path, the link to the proposal, both ways to start the UI, tests of an operation |
| `docs/usage` | A new guide with the convention for addresses; `example-app-walkthrough`, `cross-service-messaging` with the way to switch dispatch on in a hybrid host |
| `docs/development/inbox-outbox.md` | The new path; that the inbox does not remember operations of users |
| `development.coding-conventions`, `development.testing-strategy`, the instructions of the agents | The rules of R44, R45 and R49, as questions with a yes or no |
| `docs/usage/event-sourcing.md`, the walkthrough of EventSourcing | A document that does not exist is 404 |
| `docs/project/known-issues.md` | Entries that are solved go |
| `docs/reference/packages` | `NEvo.Messaging.Web` with the breaking change and the upgrade, `NEvo.Iam.AdminUi` with the option |
| READMEs of `examples/BookingSystem` and `examples/IamConsole` | Addresses, versions and identities for callers, the UI in the monolith, the scenarios of AC22 |

## Order of the work

The order approved before the audit. Rows 1 to 4, 7 and 9 are built, and row 5 is built and on hold. The breakdown after the revised design replaces the rows 5, 6, 8 and 10 to 12 (Q15).
Nothing of the write path is changed before the owner has approved that design (AC36). The example works after each row.

| # | Part | Needs |
|---|---|---|
| 1 | Lint in both front ends, with the list of known violations | – |
| 2 | F1 and F2 with their tests and pages | – |
| 3 | New addresses, Swagger, proxies, IAM prefix; UI, demo and documents follow in the same change | 2 |
| 4 | The two projects for operations; Reservations with versions and the record; the UI sends both, still with its present structure | 3 |
| 5 | The same for rooms and hotels | 4 |
| 6 | "Reserve again" in the backend, and the UI uses it | 4 |
| 7 | The UI in the monolith | 3 |
| 8 | Front end, the base: typed addresses, `answer`, step store, panel adapter, rules of the architecture test | 4, 5 |
| 9 | Screens for the new messages, drafts and conflicts, shown to the owner with their texts | – |
| 10 | Operations of a reservation; change dates; reserve | 6, 8, 9 |
| 11 | Operations of rooms; operations of hotels | 8, 9 |
| 12 | Documents, scenarios in both deployments, comparison of the screens, empty list of lint | all |
