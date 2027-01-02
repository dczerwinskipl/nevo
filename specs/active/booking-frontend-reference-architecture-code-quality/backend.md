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

**Status: F1 and F2 were approved by the owner on 2026-12-31 and are built. F4 to F10 are proposed with this design** ([D-13](decisions.md#d-13-changes-of-nevo)). What each adds to the public
API, with code of a consumer and its compatibility, is in the [draft](api-draft.md).

| Id | Package | Change | Compatibility |
|---|---|---|---|
| F1 | `NEvo.Messaging.Web` | The default path of dispatch becomes `/internal/messages/dispatch`, for the receiver **and** the sender. Today the receiver has the default prefix `/api/messages`. | **Breaking** for an application whose receiver uses the default. An explicit path stays possible and unchanged on both sides. |
| F2 | `NEvo.Iam.AdminUi` | `AdminUiOptions` gets one optional property for the base path of the management API, with the default `/iam`. `config.json` of the console contains it. | Compatible. Without the property, and with a `config.json` that lacks it, the console uses `/iam`. |
| F3 | `NEvo.Iam.Web`, `NEvo.Iam.Identity` | None. `MapNevoIam` and `MapNevoIamIdentity` already take a prefix. The default `/iam` stays. | – |
| F4 | `NEvo.Messaging.Cqrs`, `NEvo.Messaging.Web` | Commands with a result: `Command<TResult>`, its handler, dispatcher and endpoint | **Breaking** for whoever implements `ICommandDispatcher` |
| F5 | `NEvo.Messaging`, `.EntityFramework`, `.Authorization`, `.Audit`, `.Web` | Operations that can be repeated: `IRepeatableMessage`, `AddOperations()`, a store in the database, two steps in the pipeline at 350 | Addition |
| F6 | `NEvo.EntityFramework`, `NEvo.Transactions` | The version a user has seen: `HasVersion`, `RequireVersion`, `OutdatedVersionException` | Addition |
| F7 | `NEvo.Messaging.Web` | `ToHttpResult` becomes public | Addition |
| F8 | `NEvo.Messaging.Web` | `MapQueryEndpoint` takes a query without parameters | Such a query answered 400 before |
| F9 | `NEvo.Web` | `AddClientCredentials` | Addition |
| F10 | `NEvo.Iam.Identity` | `MapNevoIamIdentity` also maps `GET {prefix}/me` | **Breaking** for a host that maps this address itself |

No new package, and no new reference between packages: `NEvo.Messaging.Authorization`, `.Audit`, `.EntityFramework` and `.Web` already know `NEvo.Messaging`. A host that calls none of the new
methods runs as before.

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
| **Every command of a user** on a reservation, a room or a hotel | Requires `HotelId`: the scope in which the permission is judged. A room or reservation that is not in this hotel is 404. |
| Confirm, cancel, change period, withdraw change; change and deactivate a room; rename and delete a hotel | Require `Version`. |
| Every command of a user, creations included | Requires `OperationId`, by which a replay is recognised ([N2](behaviour.md#n2-the-identity-of-an-operation)): a UUID version 7, whose age can be told without the record. |
| Every answer of such a command | `{ "version": "…" }`, the version the operation made. A replay gets exactly the first answer, without a hint that it was one. Deleting a hotel answers 200 without a version. |
| Reserve again | `ReserveAgain(HotelId, ReservationId, NewReservationId, Version, OperationId)`. The backend takes room and dates from the former one. Needs the right to manage reservations in that hotel, like today's two commands. |
| Commands and queries between modules (`HoldRoom`, `ConfirmClaim`, `GetRoomNames`, …) | They stay as they are: no version of a user, no operation. `HoldRoom` gets a new `HoldId` for [each try](#a-hold-for-each-try). |

Which module owns what does not change. Reservations owns "Reserve again". Availability alone decides whether a hold is valid.

## How an operation is carried out

The pipeline of NEvo carries out an operation of a user from the first check to the last. A module writes a command, a handler and its rules. Nothing stands in front of the pipeline
any more. The [comparison](execution-comparison.md) with three other ways has the code of a consumer, all paths and what was tried. The new API of NEvo is in the
[draft](api-draft.md), the reasons in [Decisions](decisions.md).

### The life of an operation

```mermaid
sequenceDiagram
  participant UI
  participant P as Pipeline of NEvo
  participant D as Database of the host
  participant H as Handler of the module
  UI->>P: command with HotelId, Version, OperationId
  P->>P: readable, and an id of version 7? else 400
  rect rgba(128,128,128,0.15)
    Note over P,H: one transaction
    P->>P: permission for the hotel of the command, else 403
    P->>P: too old? then 409 operation.expired
    P->>D: insert the id of the operation. An identical request waits here
    Note over P,D: known: its result or refusal, or 409 operation.reused
    P->>H: the command
    H->>D: the entity in this hotel, else 404. Its version, else 409. The rules. Save
    H->>H: ask another module last
    P->>D: the result of the operation, the record of the audit
  end
  alt refused for good
    P->>D: after the rollback, each in a transaction of its own: the audit "failed", and the refusal
  end
  P->>UI: the answer
```

| Step | Who, and where in the pipeline | Transaction | What a caller can learn |
|---|---|---|---|
| Body readable, required fields there | ASP.NET, before the pipeline | none | that the request is wrong |
| Form of the id | operations, message stage 350 | none | the same |
| Start of the transaction, and the repetition after a lost race | engine, 400 and 500 | begins | – |
| Record of the audit is opened | audit, handler stage 150 | the open one | – |
| **Permission** for the hotel the command names | authorization, handler stage 200 | the open one | that they have no right there; not whether the hotel exists |
| Age, known or new, other contents | operations, handler stage 350 | the open one | only about their own operations |
| Entity in this hotel, version, rules, save | handler | the open one | the state, because they have the right for its hotel |
| Other module | handler, as its last step | in one host the same, between services one of its own | – |
| Result remembered, audit written | operations and audit | the open one, committed here | – |
| Refusal remembered | operations, stage 350, on the way back | one of its own, at most 5 seconds | – |

**The permission is judged once**, by the pipeline, on the hotel the command names. A handler asks again only where its use case needs another permission. Two things keep this safe:

- **The hotel of a command is a claim, not a proof.** Every handler reads the entity by its id **and** this hotel. So a user with the right for hotel A who names a room of hotel B gets
  404. A test tries this for every command.
- **A command without its binding does not work at all.** The step at 350 answers from memory without a handler. It therefore refuses, with an error that names the command, when the
  permission was not judged on the command itself. A forgotten binding is found by the first test.

**What is not disclosed.** 403 for a hotel is the same whether it exists or not, because no data was read. An id that somebody else has used is unknown, because the caller is a part of the
key. An id the caller has used themselves for another hotel is `operation.reused`, without a word about what it did.

### What is remembered

- A final refusal is a refusal of the module or an outdated version. "Not found", no permission, an error, a lost race and an answer that never came are judged anew the next time.
- **Only what is committed is remembered.** After a failure for now nothing remains, so the same id may come again, also with other contents. It is then a new operation
  ([N2](behaviour.md#n2-the-identity-of-an-operation)). That this is safe between services is shown in [A hold for each try](#a-hold-for-each-try).
- Between the rollback of a refusal and its record another copy can come first. When it has the same contents, its outcome is the answer for both. When it has others, each gets its own.
- When the record of a refusal cannot be written, the refusal is still answered, and the next try is judged anew.
- When the answer of the commit is lost, the user gets 500. The next try finds the truth.

### Two kinds of concurrency

| | A race that was lost at the store | A version the client has seen |
|---|---|---|
| Question | Did somebody write this row while I was working? | Is this still what the user looked at? |
| In code | nothing: `SaveChangesAsync` fails, and the store turns it into `ConcurrencyConflictException` | `db.RequireVersion(room, command.Version)` |
| Type | `ConcurrencyConflictException` | `OutdatedVersionException`, derived from it |
| Repeated by the host | yes, up to 3 tries, for commands and for messages between the modules | never |
| On the entity of the operation itself | the next try reads the new version, so it becomes the column on the right | 409 `concurrency-conflict`, remembered |
| On another entity, such as the room in Availability | the next try judges anew: done, or the real refusal, such as `room.not-available` | – |
| When every try loses | 503 `operation.try-again` for an operation of a user; 409 `concurrency-conflict` for other commands, as today | – |

The host switches the repetition on with what NEvo has (`DefaultRetryMode` and `Retry.RetryOnConcurrencyConflict`). A connection that broke is repaired in the same way. An unreachable
Availability is not repeated by the engine, so nobody waits longer than today; that was measured.

### Version

- `Room`, `Hotel` and `Reservation` lose their property `Version` and every line that maintains it. The module says `HasVersion()` in the mapping of the entity ([F6](api-draft.md#f6-the-version-a-user-has-seen-nevoentityframework-and-nevotransactions)).
- The column stays, so no data changes. Reads give the version as before; the text has hyphens now. It is opaque ([R12](overview.md#requirements)).
- A command that changes nothing still compares the version, writes nothing, and answers with the present one.
- The `Room` of Availability keeps its counter: no user sees it, and every change of a claim has to raise it.

### A hold for each try

A first try can leave a hold in Availability although Reservations rolled back. Until now the next try took it over, because the id of the hold was derived from the operation
([D-5](decisions.md#d-5-a-hold-for-each-try)). **That was not safe.** Two tests fail with it:

- A hold with a known id counts as held, whatever its days are. The same operation with other days was answered as done, and those days were free.
- A `ReleaseHold` of the first try that arrives late removes the hold of the second one. The reservation is stored and its days are free.

From now on:

1. Each try makes a new `HoldId`. The handler needs neither the caller nor the id of the operation for it.
2. Availability gets one more rule: **open holds of the same reservation for exactly the same days do not exclude each other.** So the next try is not blocked by what the first one left. The
   room has one guest either way. A firm claim, other days, another reservation and maintenance exclude as before.
3. Reservations refuses by itself what Availability refused until now: a proposal for exactly the days the reservation holds. The code stays `room.not-available`.

| Message of the first try that arrives late | Effect |
|---|---|
| `HoldRoom` | A hold that no reservation knows. It blocks nobody of the same reservation and days, and ends by itself (I6) |
| `ReleaseHold` | Removes that hold and no other |
| `ConfirmClaim` | Names the hold the reservation knows, as today |

A hold that was left still blocks **other** days that share a day with it, for at most the time to confirm. The user is then told that the room is not available. That is the present behaviour
of a new operation.

### Reserve again

`ReserveAgain(HotelId, ReservationId, NewReservationId, Version, OperationId) : Command<SavedReservation>, IRepeatableMessage`. Its binding is the hotel. A domain method of the former
reservation decides whether it is possible, and makes the new one:

1. Read the former one in this hotel and compare its version. It must wait for its confirmation and have no proposed dates, else `reservation.not-waiting`; its first day must still be in
   the future, else the existing code.
2. The id of the new one must be free, else `reservation.already-made`.
3. Save both reservations with one `SaveChanges`.
4. Ask Availability to hold the room for the new one, with a hold of [its own](#a-hold-for-each-try).
5. Dispatch the domain event of the cancelled one. It comes after the hold in both hosts, so the same thing happens in the same order.
6. A failure from step 4 on releases the hold, as the other handlers do today.

The answer has the version of the **new** reservation. When the former hold is still valid, Availability refuses with `room.not-available`, because it belongs to another reservation. Nobody can use
the command to make a hold longer.

### Where the code is

| Project | New or changed |
|---|---|
| `NEvo.Booking.Operations`, `NEvo.Booking.Operations.Api` | **Removed** |
| `NEvo.Booking.Hosting` | `OperationsDbContext` and its registration for both kinds of host, next to the audit log; the repetition of lost races |
| `NEvo.Booking.Reservations`, `NEvo.Booking.RoomManagement` | commands with hotel and result, bindings, handlers; one migration each that removes the old table |
| the `.Domain` projects | the version goes; `ReserveAgain`; the rule for a proposal of the same days; the rule for holds in Availability |
| the `.Api` projects | one `MapCommandEndpoint` or `MapQueryEndpoint` for each address |

**By use case** (R40, A18). Each operation has one file, named after it, with the message, its result, the validation and the handler: `ReserveRoom.cs`, `ConfirmReservation.cs`,
`FindReservations.cs`, `ChangeRoom.cs`, `PlanMaintenance.cs`. These files stand in `UseCases/`, and every module has the same folders
([D-18](decisions.md#d-18-one-layout-for-every-example-module)). In Booking the domain, the contracts and the endpoints stay projects of their own. For Reservations it means:

| Place in `NEvo.Booking.Reservations` | Contents |
|---|---|
| `ReservationsModule.cs` | what the host calls: registration only |
| `Authorization/` | permissions, scope and bindings |
| `UseCases/` | the operations, and beside them what they share: `RoomHolds.cs`, which asks Availability for a hold and gives it up after a failure |
| `Integration/` | the mappings to integration events |
| `Persistence/` | `ReservationsDbContext`, the reading through the permission, the migrations |

### The representative use case

**`ApproveRefund` in `examples/Concepts`** (Q17, AC50), next to the shop that is there. Booking has nothing like it, and Concepts is where the documentation of NEvo links to. It stays there as
the example of a write operation from the registration to the test. It meets each of the conditions:

| Condition | In the use case |
|---|---|
| Changes something that exists, with a version the user has seen | An order with a requested refund. `ApproveRefund(Guid ShopId, Guid OrderId, decimal Amount, Guid Version, Guid OperationId) : Command<ApprovedRefund>, IRepeatableMessage` |
| A rule that can refuse | More than was paid: `refund.more-than-paid`. Approved already: `refund.already-approved` |
| Permission that depends on the data | `ApproveRefunds`, bound to the shop of the command |
| Not done twice, and audited | `[Audited("refunds.approve")]` |
| Stores data and tells another module | Publishes `RefundApproved`, whose handler in the module of the accounts writes an entry |
| Answers done, repeated, refused, conflicting, forbidden | one test each, and none of them has code for it in the module |

```
examples/Concepts/NEvo.Examples.Concepts/Refunds/
  RefundsModule.cs       AddRefunds(), MapRefunds()
  ApproveRefund.cs       message, result, handler
  RenameShop.cs          the second, simple command: ICommandHandler<RenameShop>, no version, no id, no result
  RefundsDbContext.cs    orders, shops, HasVersion(); IOperationDbContext, because this host has one context only
  RefundOrder.cs         the entity and its two rules
tests/NEvo.Examples.Concepts.Tests/RefundTests.cs
```

The tree shows what was built first. `example-independence` moves the files into the folders of [D-18](decisions.md#d-18-one-layout-for-every-example-module) and corrects the model: an aggregate that
raises a domain event and answers with a `Refusal`, a mapping to `RefundApproved`, permissions in `Authorization/`, and the composition of the host outside both modules. What `RefundTests` holds stays.

It is written from the documentation alone, by an agent that has not read Booking. What that agent had to know, guess or look up in `src/` goes into its result, and each point is repaired in NEvo or
its documentation, or decided by the owner. `RenameShop` shows that a command without these needs looks as it did before.

### The UI in the monolith

- The monolith serves a folder: `Ui:Path`, default `ui` next to the host, and `../web/dist` in the settings for Development. Publishing copies `web/dist` into `ui` when it exists.
  The folder `web` becomes `NEvo.Booking.Ui` at the end of the work ([D-20](decisions.md#one-name-for-the-screens)).
- Requests are answered in this order: endpoints, files of the folder, 404 for everything else under `/api`, `/internal`, `/iam`, `/health` and `/alive`, and for the rest the page.
- `/config.json` gives the authority of the host's own sign-in scheme and the client `booking`. The page is sent with `no-cache`, and everything with `Content-Security-Policy: frame-ancestors 'self'`, as nginx does.
- Without the folder the host starts, logs once how to build the UI, and answers `/` with the same sentence.
- The identity host accepts `http://localhost:7210` for `booking`: `/callback` and `/signed-out`.
- In CI nothing is added. The job `web` builds the UI already, and the host tests use a folder with made-up files.

## Data and persistence

**The operations** are in one table for each host, `operations.Operations`, in the database the modules of that host use. It belongs to the host, like the log of the audit: no module reads
or writes it. The tables `UserOperations` of the two modules go.

| Column | Contents |
|---|---|
| `Caller`, `OperationId` | the key: kind and id of the caller, such as `user:42`, and the id |
| `Fingerprint` | SHA-256 of the type of the command and all its fields, hotel and version included, without the technical id and time of the message |
| `Code`, `Detail` | of a final refusal; empty when it was done |
| `Result` | what the handler returned, as JSON; empty for a deletion |
| `ExpiresAt` | 7 days after the later of two times, the one in the id and the one of the request; it has an index |

**Cleaning.** NEvo brings a hosted service. Once an hour it removes rows whose end is more than an hour ago, 500 at a time, each portion in its own transaction. Several hosts can do it at once. When it
does not run, only the table grows: an old id is refused by its age, not by its row.

**Changing over.** Rows of the old tables are not taken along. A request whose answer was lost just before the update and is repeated just after it is judged by its version or by the id of the new
entity. So it is a conflict or "already made", and never done twice.

What must hold:

- The version belongs to the row of the entity and is checked in the same statement that writes it. An operation that would write nothing still has to be
  refused when its version is outdated.
- A hotel added again with an id used before gets versions that never equal the old ones. A counter that starts anew does not satisfy that.
- **The record of an operation** holds the caller, the id, what is needed to tell the operation from another one, the outcome, and the time after which it goes. It holds no more of the
  contents than the comparison and the answer need.
- An outcome is recorded with its effect: "done" in the transaction of the change, so neither exists without the other. A final refusal is recorded after the rollback.
- Two requests with the same identity are kept apart by the database, not by the memory of one host.
- A host that stopped leaves nothing that has to be repaired: its transaction ends with it.
- Nothing is recorded for a request that cannot be read or is not authorized.
- Records are kept for 7 days, configurable, and always longer than the 24 hours of the UI. The cleaning removes them in small portions, does not disturb running
  commands, and may run in several instances at the same time. When the cleaning does not run, the behaviour stays correct.
- Each module keeps its data to itself.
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
| I8 | What an identity stands for never changes once its operation was done or refused for good, for as long as that is remembered. An identity that is too old is never carried out. |
| I9 | Both deployments have the same addresses, codes and business results. |
| I10 | A message of an earlier try, however late, never changes what a later try has stored or holds. |

## Errors and recovery

### Answers

In the order of [N1](behaviour.md#n1-the-order-in-which-a-request-is-judged).

| Case | Status | Code |
|---|---|---|
| Not signed in | 401 | – |
| No right for this hotel, also a hotel that does not exist | 403 | as today |
| Hotel, version or identity missing, or a body that cannot be read | 400 | – |
| Identity that is no UUID version 7, or more than a day in the future | 400 | `operation.malformed` |
| Room or reservation unknown, or not in this hotel; a hotel the user has the right for and that is not there | 404 | `not-found` |
| Version outdated | 409 | `concurrency-conflict` |
| Two different operations on the same entity at the same moment | 409 for the later one | `concurrency-conflict` |
| Lost race on something else, such as the room in Availability | the host tries again; the answer is the one of that try | – |
| Every try of the host lost its race | 503 | `operation.try-again` |
| Id of a creation is already used, and it is not a replay | as today | `reservation.already-made`, `room.already-registered`, `hotel.already-added` |
| Same identity with other contents | 409, never "done" | `operation.reused` |
| Identity too old, a deletion included | 409, never "done" | `operation.expired` |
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
| Failure after the hold, before the commit | nothing | the hold stays and ends by itself | everything is rolled back | tries again, which gets a hold of its own |
| The process stops after the hold | nothing | the hold stays and ends by itself | everything is rolled back | the same |
| The result of the commit is not known | both or nothing | with the reservation: its hold; without: ends by itself | the same as Reservations | tries again; the replay tells which |
| Done, the answer to the user is lost | both | the hold of the new one | the same | tries again; answered as done |
| Done, the event about the cancelled one arrives late | both | the former hold has ended already and does not block; the outbox delivers the event later | arrives with the commit | nothing |

- The new hold is for the id of the new reservation. The event about the former one removes only claims of the former one, so the order of both does
  not matter.
- **Consistent at once** is only Reservations. Availability follows, by the hold before and by the event after. The documentation says this and does not call
  the two atomic, except for the shared transaction of the monolith.
- Trying again is not blocked by a hold that was left for the same reservation and days ([D-5](decisions.md#d-5-a-hold-for-each-try)), and gets one of its own. Other days that touch it can
  find the room taken until it ends. The same holds for reserving and for changing the dates.
- V2 is decided by this table: each row has a test or a proof before the message is removed.

## Verification

| What | How |
|---|---|
| Versions, replays, order of checks | API tests for every command, in the monolith and the services, also without the right and with a broken rule |
| A hold for each try (D-5, T11, T46 to T48, I5, I10) | Services: a first try leaves a hold; the same id comes with the same and with other days; then the messages of the first try arrive once more, in each order. For reserving, changing dates and reserving again. The days that are stored are held, and can be confirmed. Monolith: the same without late messages. SQL Server: two requests with one id and different days at two hosts at the same moment, the first one done and failing. All of it was written and passed in the trial |
| Operations | In the package: every outcome of N2, order of the steps, missing binding, missing store, nested commands, age and cleaning with a clock that is set. In Booking: one scenario of each kind |
| Scope of a command | For every command: the right for hotel A and an entity of hotel B gives 404; no right gives the same 403 for a hotel that exists and one that does not; the same id with another hotel is `operation.reused` |
| Two operations at the same moment, the same one twice included | Tests on SQL Server, because SQLite allows one writer at a time |
| A host that stops | A test ends the database connection of a running operation from outside; another one loses the answer of the commit, before and after it |
| Audit | Each row of [N10](behaviour.md#n10-what-the-audit-records), a hidden and an unknown entity included |
| Refusals and unexpected failures | API tests for each endpoint of the [changed answers](behaviour.md#answers-of-the-api-that-change-with-the-audit), once with a refusal and once with a failure |
| Two kinds of concurrency | A test for each column of the [table](#two-kinds-of-concurrency), also with the repetition of lost races switched on |
| The UI in the monolith | A folder with made-up files: page, file, address of a panel, unknown addresses, `config.json`, headers; and without the folder |
| Each row of the failure table | Tests that stop or silence Availability, lose its answer, and fail before the commit |
| The mapping | A test that compares the paths of each host with a list, in Development and in Production. In Production there is no Swagger. The monolith has no `/internal` |
| The gateway | `/internal/…`, `/api/iam`, `/api/swagger` and unknown paths under `/api` give 404 at the web host of the services |
| Hybrid deployment | A test host with several modules, with dispatch switched on and off |
| Protection of dispatch | The existing tests, at the new path: a user and an unknown service are refused |
| The layout of a module ([D-18](decisions.md#d-18-one-layout-for-every-example-module)) | By types, for each module, with a counterexample that fails: permissions, scopes and bindings are in `*.Authorization`, and the domain references no messaging, persistence or authorization, except the aggregate of EventSourcing. The rest is a question of the review |
| F1 | Tests of the package: sender and receiver with the default, both with the same explicit path, a full `BaseAddress` as today, and a receiver with both paths |
| F2 | Tests of the package and of the console: default, a path of its own, and a `config.json` without the property. Both consoles use the same built files |
| Swagger | Signing in from `/api/swagger` works in each host in Development |
| Callers | A search finds no old path in the UI, the tests, the demo scripts, the proxies and the documentation |

### Guarantees and their tests

The list of AC48. The tests of today are named by their method; they are in `tests/NEvo.Booking.Tests`. "Three times" means once for reservations, rooms and
hotels. The last Task replaces the right column by the names of the tests.

| Guarantee | Scenarios | Held today by | Held then by |
|---|---|---|---|
| Order of judging | T4, T5 | `ChangeRoom_NoOpAndStaleVersionWithBrokenRule_JudgesVersionBeforeBusinessRules`, `HotelChanges_NoOpAndStaleVersionWithBrokenRule_JudgesVersionBeforeBusinessRules`; for reservations a part of `Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation` | the same for each module, one test for each command |
| A replay has no effect and is judged by the present right; nothing is remembered without a right | T6, T8, T29 | `Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation`, three times; `RoomManagement_SameUserLosingRightAfterChangeOrDeletion_RefusesWithoutLeakingReplay` | separate tests: replay, lost right, nothing remembered |
| One effect at two hosts and after a stopped transaction | T28 | `Operations_OnTwoHosts_SurviveDuplicateRequestsAndKilledTransactions`. **`RoomOperations_OnTwoHosts_…` fails**: it deletes a hotel in which it registered rooms ([A25](audit.md#execution-of-an-operation)). So for rooms and hotels nothing holds this today | both, the second one repaired; passed in the trial |
| Two different operations on one entity | T1 | `SimultaneousWrites_DifferentOperationsOnSameRoomAndHotel_ExactlyOneWins` | the same, and one for reservations |
| An identity never changes its meaning after an outcome | T10 | `Operations_SameIdentityForDifferentKindOfOperation_RefusesAsReused`, `RoomOperations_SameIdentityForDifferentKindOfOperation_RefusesAsReused` | the same |
| A failed try leaves nothing that harms the next one | T46 to T48 | `Hold_AfterRollbackOnAnotherHost_RecoversOnlyTheCallersOwnDays`, without other contents and without late messages | that one with the changed rule, and the new tests of the trial |
| Users are independent | T11, T11a | `RoomOperations_OtherUserWithSameOperationId_IsIndependent`, `HotelOperations_OtherUserWithSameOperationId_IsIndependent`, `Hold_SameUuidForTwoUsers_KeepsIndependentPeriods` | the same |
| A refusal is final for its identity | T26 | `Reserve_AfterTheRoomIsFree_ReplaysTheRefusal` | the same |
| Too old is never carried out | T30, T31 | `Operations_AfterExpiry_AreNeverAppliedEvenAfterCleanup`, `RoomOperations_AfterExpiry_AreNeverAppliedEvenAfterCleanup`, `HotelOperations_AfterExpiry_AreNeverAppliedEvenAfterCleanup` | the same, with `operation.expired` for the deletion too |
| A deletion that is repeated | T3, T14 | `DeleteHotel_RecreatedWithSameId_OldTokensFailAndEarlierDeletionReplayLeavesNewHotelIntact` | the same |
| A create never updates | T19 | `RegisterRoom_ChangedCreateWithSameRoomId_RefusesAndNeverUpdates`, `AddHotel_ChangedCreateWithSameHotelId_RefusesAndNeverUpdates` | the same |
| A lost race has no effect, and ends in the real answer | T44, T49 | `Operation_WhoseEventLosesARace_…`, `Reserve_TwoSimultaneous_…`, `PlanMaintenance_LosingToAHold_…`, which expect "try again" | the same tests, which expect the outcome of the next try |
| Audit of a first request | T40, T41 | `Room_EveryChange_IsAuditedWithWhoMadeIt` for done, refused and denied. **No test** for an unknown entity, which is why A24 was not noticed | one test with every row of N10; written for the trial |
| Audit of a replay | T41, T42 | A part of `Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation`. **No test** for a replay without the right | the same test |

## Documentation impact

| Document | Change |
|---|---|
| `development.react-code` | Stores of a step, one reader of an answer, drafts with only what was entered, rendering from the address. Nothing is removed or softened |
| `development.booking-frontend` | Folders, directions, how an operation is written, the panel adapter, the store; the parts about reading before sending and receivers go |
| `development.iam-frontend`, `development.nevo-ui`, `development.local-setup`, `development.testing-strategy` | Lint, the base path, the link to the proposal, both ways to start the UI, tests of an operation |
| `docs/usage` | A new guide with the convention for addresses; `example-app-walkthrough`, `cross-service-messaging` with the way to switch dispatch on in a hybrid host |
| `docs/usage` | A new guide, "Operations a user can repeat": registration, command, handler, version, answers, what is stored; it shows the [life of an operation](#the-life-of-an-operation) (AC41). `commands` with results, `audit` with replays, `authorization` with the binding of a command, `choosing-packages` |
| `docs/development/messaging-pipeline.md`, `processing-model.md`, `failure-semantics.md`, `extension-points.md`, `transaction-model.md` | The two steps at 350, `OutdatedVersionException`, what is repeated and what is not |
| `docs/development/inbox-outbox.md` | The new path; that the inbox does not remember operations of users, with the difference in one table |
| `development.coding-conventions`, `development.testing-strategy`, the instructions of the agents | The rules of R44, R45 and R49, as [questions with a yes or no](audit.md#guidance-that-can-be-checked) |
| `development.coding-conventions`, `docs/usage/domain-driven-design.md`, the instructions of the agents | The layout of a module, and the border between the domain and a handler ([D-18](decisions.md#d-18-one-layout-for-every-example-module)) |
| `docs/usage/application-modules.md`, new | [A module from the table to the screen](decisions.md#d-20-a-module-from-the-table-to-the-screen): where the screens go, how a module and the screens are connected to the monolith and to a service, and plain data |
| `docs/usage/repeatable-operations.md` | The refund as it is after the correction of its model |
| `docs/usage/event-sourcing.md`, the walkthrough of EventSourcing | A document that does not exist is 404 |
| `docs/project/known-issues.md` | Entries that are solved go |
| `docs/reference/packages` | `NEvo.Messaging.Web` with the breaking change and the upgrade, `NEvo.Iam.AdminUi` with the option; every package of F4 to F10, with the notes for the upgrade of F4 and F10 |
| READMEs of `examples/BookingSystem` and `examples/IamConsole` | Addresses, versions and identities for callers, the UI in the monolith, the scenarios of AC22 |

## Order of the work

The order approved before the audit had twelve rows. Rows 1 to 4, 7 and 9 are built; row 5 is built and on hold. This order replaces the rest (Q15). The example works after each row, and rows without a
common need can be done at the same time.

| # | Part | Repairs | Needs |
|---|---|---|---|
| 1 | Guidance: the [questions](audit.md#guidance-that-can-be-checked) for designer, implementer and reviewer, tried on the old draft and the present write path | A20, R45, R49 | – |
| 1a | The [layout of a module](decisions.md#d-18-one-layout-for-every-example-module): the convention, the guides and the questions of the review, with [screens, connection and plain data](decisions.md#d-20-a-module-from-the-table-to-the-screen). Before row 7 | R40, R43 | 1 |
| 2 | NEvo: results of commands, `ToHttpResult`, queries without parameters (F4, F7, F8); `my-rights` uses them | A7, A9, A10 | – |
| 3 | NEvo: the version of an entity (F6) | A8 | – |
| 4 | NEvo: repeatable operations (F5), with cleaning, guide and tests of the package | A1 to A6, A24 | 2, 3 |
| 5 | Booking: a hold for each try, in Availability and Reservations | D-5 | – |
| 6 | Booking, Reservations: the new way, by use case; the table of the host; repetition of lost races; `hotelId` in UI, demo and documents | A1 to A8, A18, A21 | 4, 5 |
| 7 | Booking, rooms and hotels: the same, in the new folders; the files of Reservations move too; the two old projects go. This is what becomes of `management-writes` | A1 to A9, A18, A21, A24, A25 | 6 |
| 8 | "Reserve again" (`reserve-again`, with the new form) | R15 | 6 |
| 9 | **The front end goes on**: `web-core`, `management-ui`, `reservation-ui`, as planned | | 7, 8 |
| 10 | The representative use case, written from the documentation alone | R48 | 4 |
| 11 | NEvo: client credentials and `me` (F9, F10); Booking and the host of the console use them | A11, A14, A16, A26 | 2 |
| 12 | The other examples: EventSourcing, Concepts, the setups, Availability by use case, the overdue list | A12, A13, A16, A18, A19, A22, A23, S1 to S3, S6, S7 | 1a, 2, 11 |
| 12a | The Booking UI: its [name](decisions.md#one-name-for-the-screens) and its start in both setups of Aspire. After the last Task that changes screens | R43 | 1a, 9, 12 |
| 13 | Documents, scenarios in both deployments, comparison of the screens, the lists of AC37 and AC48 | | all |

The front end waits for the rows 2 to 8 only. Its Tasks change in one thing: every command sends `hotelId`, and an answer has no `replayed`.
