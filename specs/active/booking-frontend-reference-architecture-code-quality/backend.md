# Design & contracts

What the contracts must guarantee, all addresses, and the changes of the framework. **How** a version is sent and how a replay is
recognised is left to the solution design (Q1 and Q2 in the [overview](overview.md#open-questions)).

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

**Status: approved by the owner on 2026-12-31.** The paths are the same in both deployments. "Host" is the service that answers in the services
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

**Status: F1 and F2 approved by the owner on 2026-12-31.** The exact names of what they add to the public API are shown to the owner with the design.

| Id | Package | Change | Compatibility |
|---|---|---|---|
| F1 | `NEvo.Messaging.Web` | The default path of dispatch becomes `/internal/messages/dispatch`, for the receiver **and** the sender. Today the receiver has the default prefix `/api/messages`. | **Breaking** for an application whose receiver uses the default. An explicit path stays possible and unchanged on both sides. |
| F2 | `NEvo.Iam.AdminUi` | `AdminUiOptions` gets one optional property for the base path of the management API, with the default `/iam`. `config.json` of the console contains it. | Compatible. Without the property, and with a `config.json` that lacks it, the console uses `/iam`. |
| F3 | `NEvo.Iam.Web`, `NEvo.Iam.Identity` | None. `MapNevoIam` and `MapNevoIamIdentity` already take a prefix. The default `/iam` stays. | – |

**F1, sender and receiver.** Today only the receiver has a default. A sender writes the whole address by hand into `BaseAddress`, for example
`https://host/api/messages/`, so both sides agree only through the documentation. From now on:

- There is one public definition of the default path. The receiver uses it when no prefix is given.
- A sender that names only the host can use the same default without writing the path. This needs a small addition to the public API, and its form belongs to
  the design.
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

At the level of requirements; names and form are decided in the design.

| Contract | Change |
|---|---|
| Every read with a reservation, room or hotel | Gives its version. It is opaque: documented as text without meaning. |
| Confirm, cancel, change period, withdraw change; change and deactivate a room; rename and delete a hotel | Require the version. |
| Every command of a user on a reservation, a room or a hotel, creations included | Requires an identity by which a replay is recognised ([N2](behaviour.md#n2-the-identity-of-an-operation)). Its age can be told without the record. |
| Reserve again | Takes the former reservation, its version and the id for the new one. The backend takes hotel, room and dates from the former one. Needs the right to manage reservations in that hotel, like today's two commands. |
| Commands and queries between modules (`HoldRoom`, `ConfirmClaim`, `GetRoomNames`, …) | No version of a user. They stay as they are, except where "Reserve again" needs it. |

Which module owns what does not change. Reservations owns "Reserve again". Availability alone decides whether a hold is valid.

## Data and persistence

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
| Version or identity missing or unreadable | 400 | one code for all modules |
| Entity unknown or hidden | 404 | `not-found` |
| Version outdated | 409 | `concurrency-conflict` |
| Two different operations at the same moment | 409 for the later one | `concurrency-conflict` |
| Id of a creation is already used, and it is not a replay | as today | `reservation.already-made`, `room.already-registered`, `hotel.already-added` |
| Same identity with other contents | 409, never "done" | a code of its own, not `concurrency-conflict` |
| Identity too old | 409, never "done" | a code of its own |
| The same operation is still running | the result of the first, or an answer to try again | a code that says "for now" |
| Failed for now, certainly without effect | as today for the failure | told apart from a refusal by its code or by its absence |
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
| Failure after the hold, before the commit | nothing | the hold stays and ends by itself | everything is rolled back | tries again; until the hold ends, the room can look taken |
| The process stops after the hold | nothing | the hold stays and ends by itself | everything is rolled back | the same |
| The result of the commit is not known | both or nothing | with the reservation: its hold; without: ends by itself | the same as Reservations | tries again; the replay tells which |
| Done, the answer to the user is lost | both | the hold of the new one | the same | tries again; answered as done |
| Done, the event about the cancelled one arrives late | both | the former hold has ended already and does not block; the outbox delivers the event later | arrives with the commit | nothing |

- The new hold is for the id of the new reservation. The event about the former one removes only claims of the former one, so the order of both does
  not matter.
- **Consistent at once** is only Reservations. Availability follows, by the hold before and by the event after. The documentation says this and does not call
  the two atomic, except for the shared transaction of the monolith.
- Whether trying again can take over a hold that was left, instead of waiting for its end, is an open question for the design (Q9).
- V2 is decided by this table: each row has a test or a proof before the message is removed.

## Verification

| What | How |
|---|---|
| Versions, replays, order of checks | API tests for every command, in the monolith and the services, also without the right and with a broken rule |
| Record of operations | Every outcome of N2, a host that stops at each point, age and cleaning with a clock that is set, the replay of a deletion with recorded scope |
| Two operations at the same moment, the same one twice included | Tests on SQL Server, because SQLite allows one writer at a time |
| Each row of the failure table | Tests that stop or silence Availability, lose its answer, and fail before the commit |
| The mapping | A test that compares the paths of each host with a list, in Development and in Production. In Production there is no Swagger. The monolith has no `/internal` |
| The gateway | `/internal/…`, `/api/iam`, `/api/swagger` and unknown paths under `/api` give 404 at the web host of the services |
| Hybrid deployment | A test host with several modules, with dispatch switched on and off |
| Protection of dispatch | The existing tests, at the new path: a user and an unknown service are refused |
| F1 | Tests of the package: sender and receiver with the default, both with the same explicit path, a full `BaseAddress` as today, and a receiver with both paths |
| F2 | Tests of the package and of the console: default, a path of its own, and a `config.json` without the property. Both consoles use the same built files |
| Swagger | Signing in from `/api/swagger` works in each host in Development |
| Callers | A search finds no old path in the UI, the tests, the demo scripts, the proxies and the documentation |
