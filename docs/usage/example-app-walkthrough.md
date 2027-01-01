---
id: guides.example-app-walkthrough
type: product
title: Booking system walkthrough
status: current
summary: >
  The example application in examples/BookingSystem, a hotel booking system: why to start with a monolith and what a split
  into services costs. The same scenario in one host and in three, what a failure does in each, and when to use a command
  and when an event.
read_when:
  - running or exploring the NEvo example application end to end
  - deciding between a modular monolith and microservices
  - deciding how modules of one application should talk to each other
---

# Booking system walkthrough

## Goal

[`examples/BookingSystem`](../../examples/BookingSystem/README.md) books rooms of several hotels. Its modules run in one
monolith or as three services, with the same business logic. This guide runs one scenario both ways, so that you see why to
start with the monolith and what a split costs.

## The three modules

| Module | What it decides | Its users |
|---|---|---|
| **RoomManagement** | Hotel names and the rooms in each hotel, including their names, capacities and whether they are in use | Hotel manager |
| **Availability** | Who has a room on which days, and whether a hold on it is still valid. It also plans maintenance | Maintenance planner, reception |
| **Reservations** | What a guest has reserved: the period, a proposed new period, confirmed or cancelled | Reception, hotel manager |

A reservation exists only with a **hold** on the room: Reservations asks Availability to hold it, and the hold ends after 15
minutes unless reception confirms. Confirming makes the hold a firm claim. Periods are whole days, and the last day is free.

The modules talk in three ways:

- Reservations sends **commands** to Availability (`HoldRoom`, `ConfirmClaim`, `ReleaseHold`), because it needs the answer now.
- Modules publish **events** about what has happened (`RoomRegistered`, `RoomDeactivated`, `ReservationCancelled`,
  `PeriodGivenUp`).
- Reservations asks RoomManagement with one **query** for the names of rooms, for display only.

## How the modules are built

Only the modules with rules have a domain model ([when to use one](domain-driven-design.md#1-decide-whether-a-module-needs-it)):

- **Reservations** changes its aggregate
  [`Reservation`](../../examples/BookingSystem/NEvo.Booking.Reservations.Domain/Reservation.cs), saves and dispatches. Two
  domain events become the events for others, in
  [`ReservationIntegrationEvents.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations/Integration/ReservationIntegrationEvents.cs):
  `HoldGivenUp` becomes `PeriodGivenUp`, and `Cancelled` becomes `ReservationCancelled`.
- **Availability** changes its aggregate [`Room`](../../examples/BookingSystem/NEvo.Booking.Availability.Domain/Room.cs).
  Its maintenance events are not announced, because no other module has anything to do. A domain event handler,
  [`MaintenanceAuditTrail`](../../examples/BookingSystem/NEvo.Booking.Availability/UseCases/MaintenanceAuditTrail.cs), writes the
  audit entries in the transaction of the command.
- **RoomManagement** only keeps data. It references no DDD package, and its
  [handlers](../../examples/BookingSystem/NEvo.Booking.RoomManagement/UseCases/RegisterRoom.cs) publish `RoomRegistered` and
  `RoomDeactivated` with `IEventPublisher`.

Ids are typed inside Reservations and Availability. Commands, events and HTTP keep `Guid`.

## Prerequisites

Follow [Local setup](../development/local-setup.md#example-applications): the .NET SDK, Docker with Linux containers, a
trusted local HTTPS certificate and Node 24. The commands below are for a bash shell (Git Bash on Windows) in the
repository root.

## Try the screens

Follow the [Compose instructions](../../examples/BookingSystem/README.md#docker-compose-ui-and-microservices)
to sign in as `rafal` and confirm a stay at Hotel A. The screens use the three services. The calls below also work
in the monolith. Try the screens and the calls in separate runs so you do not compete for the same room.

| On screen | What happens in the API |
|---|---|
| As `maria`, open **Rooms**, choose **Add room** and give A 103 a capacity of two. | Posting to `/api/room-management/rooms` registers the room. It can take a moment to appear in free rooms. |
| As `rafal`, choose **Add reservation** and select arrival and departure. Pick a room and check **Summary**. | The search reads `/api/availability/free-rooms`. Looking at a room gives you no hold. |
| Choose **Reserve room**, then **Confirm reservation** before the deadline. | The first call creates a pending reservation. The second calls `/confirm`. Find the confirmed stay in **Current**. |
| Open the stay, choose **Change dates**, select non-overlapping nights and choose **Hold new dates**. | The proposal appears alongside the original dates in **Waiting**. **Keep present dates** withdraws it. **Confirm new dates** replaces the original stay. |
| Choose **Cancel reservation** and answer the question. | After `/cancel`, look in **Past and cancelled**. Availability releases the nights when it receives the event. |

To see why a hotel can lack a name, sign in as `anna` and open **Hotels**. Her grants include a third hotel
besides Hotel A and Hotel B. Select **No name**, enter a name and choose **Save name**. RoomManagement
stores names through `/api/room-management/hotels` and
`/api/room-management/hotels/rename`. Deleting the empty hotel removes its name
but leaves Anna's grant, so she can name it again. Even a room out of use prevents deletion.

## The scenario in the monolith

Start the monolith and wait until every resource in the dashboard is **Running** and **Healthy**:

```bash
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile monolith
```

In a second terminal, create the [demo data](../development/local-setup.md#demo-data): the users, the hotels with a few
rooms and some reservations, which the lists below show too:

```bash
node examples/BookingSystem/demo/demo-data.mjs monolith
```

Then set up your shell. The script's `token` command signs a user in and prints an access token, which is valid for 30
minutes. The ids of the new room and reservation are random, so you can repeat the scenario.

```bash
ROOMS=http://localhost:7210
AVAILABILITY=http://localhost:7210
RESERVATIONS=http://localhost:7210

HOTEL=00000000-0000-0000-0000-00000000000a
MARIA=$(node examples/BookingSystem/demo/demo-data.mjs token maria)   # hotel manager
RAFAL=$(node examples/BookingSystem/demo/demo-data.mjs token rafal)   # reception
ROOM=$(node -p "crypto.randomUUID()")
STAY=$(node -p "crypto.randomUUID()")

post() { curl -s -w ' [%{http_code}]\n' "$1" -H "Authorization: Bearer $2" -H 'Content-Type: application/json' -d "$3"; }
get()  { curl -s -w ' [%{http_code}]\n' "$1" -H "Authorization: Bearer $2"; }
free() { get "$AVAILABILITY/api/availability/free-rooms?start=$1&end=$2&hotelId=$HOTEL" "$RAFAL"; }
list() { get "$RESERVATIONS/api/reservations?hotelId=$HOTEL&take=100" "$RAFAL"; }
operation() { node -p "const t=Date.now().toString(16).padStart(12,'0'); t.slice(0,8)+'-'+t.slice(8)+'-7'+crypto.randomUUID().slice(15)"; }
reservation() {
  local version=""
  if [ -n "$1" ]; then
    version=$(curl -fsS "$RESERVATIONS/api/reservations/$STAY" -H "Authorization: Bearer $RAFAL" |
      node -p "JSON.parse(require('fs').readFileSync(0,'utf8')).version") || return
    post "$RESERVATIONS/api/reservations$1" "$RAFAL" "{\"hotelId\":\"$HOTEL\",\"reservationId\":\"$STAY\",\"operationId\":\"$(operation)\",\"version\":\"$version\"$2}"
  else
    post "$RESERVATIONS/api/reservations" "$RAFAL" "{\"hotelId\":\"$HOTEL\",\"reservationId\":\"$STAY\",\"operationId\":\"$(operation)\"$2}"
  fi
}
reserve() { reservation "" ",\"roomId\":\"$ROOM\",\"start\":\"$1\",\"end\":\"$2\""; }
change() { reservation /change-period ",\"start\":\"$1\",\"end\":\"$2\""; }
```

Each answer ends with its status. Reservation, room and hotel commands all use NEvo's repeatable-operation pipeline and return `{ "version": "..." }` with the opaque version they made (identical bytes on replay; no `replayed` field). Deleting a hotel answers `200` with `{}`. Changing and deactivating a room require `hotelId` alongside `roomId`, `version` and `operationId`. Each call above starts a new operation with a UUIDv7. For a lost answer or `503 operation.try-again`, repeat the exact JSON including the same UUID, hotel and version. A replay returns the original result, so read the entity again. Changing the request requires a new UUID (`409 operation.reused`). An expired UUID gives `409 operation.expired`. Operations are remembered per host for seven days by default (`OperationOptions.Retention`, longer than 24 hours), and store races retry up to three times automatically.

### Register, reserve, confirm

```bash
post "$ROOMS/api/room-management/rooms" "$MARIA" "{\"operationId\":\"$(operation)\",\"roomId\":\"$ROOM\",\"hotelId\":\"$HOTEL\",\"name\":\"A 103\",\"capacity\":2}"
sleep 3
free 2030-03-01 2030-03-05        # the new room is in the list
reserve 2030-03-01 2030-03-05
list                              # Pending, with confirmBy and the room name
reservation /confirm
list                              # Confirmed
```

Availability learns some things from events: a new room, and the days that a confirmed change, a withdrawal or a
cancellation gives up. In the monolith that happens in the same transaction. Between services the outbox sends the event a
moment later, so until then the new room is unknown and the given up days are still taken. The `sleep 3` lines wait for
that. If an answer still shows the old state, wait a little and repeat the command.

### Change the period

The new period must have **no day in common** with the one the reservation holds. Two claims on a room never overlap, also
two of one reservation, so a stay cannot be extended, shortened or shifted by a few days as a change:

```bash
change 2030-03-03 2030-03-07      # 409 room.not-available: the reservation itself has these days
```

To do that, reception cancels and reserves again, and can lose the room in between. A period with other days is first a
**proposal**: the reservation keeps its period until reception confirms.

```bash
change 2030-03-10 2030-03-14
list                              # still 03-01 to 03-05, with a proposal
reservation /withdraw-change      # the proposal is gone, the period stays
change 2030-03-17 2030-03-21
reservation /confirm              # takes over the proposal and gives up the old days
list                              # Confirmed, 03-17 to 03-21
sleep 3
free 2030-03-01 2030-03-05        # the room is in the list again
```

### Cancel

```bash
reservation /cancel
sleep 3
free 2030-03-17 2030-03-21        # the room is in the list
list                              # Cancelled
```

## The same scenario with three services

Stop AppHost with `Ctrl+C` and start the other setup:

```bash
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile microservices
```

```bash
node examples/BookingSystem/demo/demo-data.mjs microservices
```

In your shell only the addresses change; the tokens, the functions and every command above stay. Take new ids first:

```bash
ROOMS=http://localhost:7211
AVAILABILITY=http://localhost:7212
RESERVATIONS=http://localhost:7213
ROOM=$(node -p "crypto.randomUUID()")
STAY=$(node -p "crypto.randomUUID()")
```

Run [the scenario](#register-reserve-confirm) again. The statuses and the final states are the same. The difference is
time: what an event brings to Availability is there a moment later, which is one cost of the split.

### What changed

Only hosts and configuration. The Domain, module and Contracts projects are the same, and so are the handlers and the
endpoints. The monolith composes them with one database and one transaction. A service composes one module and adds:

| The split needs | Where |
|---|---|
| A database per module, an outbox and an inbox with their tables | `NEvo.Booking.ServiceHosting` |
| `/internal/messages/dispatch`, open to other services only | `ServiceHosting`, the `.Service` hosts |
| Calls with client credentials, and a secret for each calling service | `ServiceHosting`, AppHost, the identity host |
| Addresses of the other services and time limits for calls | The `.Service` hosts |
| Roles without embedded IAM: configured, or from the token | The `.Service` hosts |

`NEvo.Booking.Hosting` is what every host needs, split or not. `NEvo.Booking.ServiceHosting` is what only a split needs, and
the monolith does not reference it: that project is the cost. Beyond code, you now run four processes and more databases,
events arrive later instead of in the same transaction, and every call between services can fail.

### Cross-service dispatch

A service calls another **as itself**, with a client-credentials token of the identity host, never with the token of the
user. Permissions are checked on the command of the user, where it arrives. The commands between modules carry none:
`/internal/messages/dispatch` as a whole requires a permission that only other services have (`availability.call`), so a user who sends
`HoldRoom` there gets `403`. The proxy of the UI never publishes the path. Sender and receiver both use the default of NEvo, so
the example writes it nowhere. See [Cross-service messaging](cross-service-messaging.md) and
[Addresses of an HTTP API](api-addresses.md).

## What a failure does

| Situation | Monolith | Microservices |
|---|---|---|
| Availability refuses | Everything rolled back; `409` with the code | Reservation rolled back; the same `409` with the same code |
| Error after the hold | Everything rolled back | The handler releases the hold; otherwise it ends after 15 minutes |
| Crash after the hold | Everything rolled back | The hold ends after 15 minutes |
| Availability is down | Cannot happen | Reserving, changing and confirming fail with `500` and store nothing. Cancelling and withdrawing a change work, and the room is freed later |
| The identity host is slow or down | Users cannot sign in; nothing else changes | Nothing changes for others while a service still has a token, up to 30 minutes. After that, or after a restart of the service, it gets none. Reserving, changing and confirming then fail with `500` and store nothing. Cancelling and withdrawing work for users who are signed in, but a service that restarted during the outage answers them with `401`. Lists show rooms without names. Events wait, and no attempt is counted |
| One answer to a confirmation lost | Cannot happen | The second try succeeds |
| Database or outbox table of a service missing or down | The host does not start, or requests fail | A service without its database does not start, and requests that need the missing database or table fail. A running service keeps running: its worker logs the error, pauses and goes on, and events arrive later |
| Both answers to a confirmation lost, or a crash while confirming | Cannot happen, or everything rolled back | A firm claim that Reservations does not know. Reception finds it in the overdue list |

The limits behind it: a call to Availability takes at most 5 seconds, getting a token at most 2, asking for room names at
most 2. A confirmation without an answer is sent once more, with the same message, so the inbox recognizes it. The hold
itself lasts 15 minutes (`Reservations:TimeToConfirm`).

You can repeat the first, fourth and fifth row. The others need a lost answer, a crash or a broken database at the right
moment; the tests in `tests/NEvo.Booking.Tests` (`MonolithFailureTests`, `ServicesFailureTests` and
`ServicesRepeatedMessageTests`) produce them.

### Stop one service while using the screens

With Compose running, sign in as `rafal` and open **Reservations**. From `examples/BookingSystem`,
run the stop command in one row. Switch views to get a fresh list. Restart that service and retry before
moving to the next row. The screens tell reception which work can continue.

| Stop | What to try | Restart |
|---|---|---|
| `docker compose stop rooms` (RoomManagement) | Reservations still load. A notice explains that room names are unavailable. The dates and status are current. | `docker compose start rooms` |
| `docker compose stop availability` (Availability) | **Add reservation** cannot check free rooms. Try confirming a waiting hold. The panel reports the failure and lets you retry. Cancelling still works, but the nights are released later. | `docker compose start availability` |
| `docker compose stop reservations` (Reservations) | The list cannot refresh. A loading error offers a retry. An error here does not mean there are no stays. | `docker compose start reservations` |

### A refusal, in both setups

```bash
STAY=$(node -p "crypto.randomUUID()"); reserve 2030-05-01 2030-05-05    # 200
STAY=$(node -p "crypto.randomUUID()"); reserve 2030-05-03 2030-05-07    # 409 room.not-available
list                                                                     # the second one does not exist
```

### Availability is down

With `microservices` running, reserve one stay and confirm another with a proposal:

```bash
PENDING=$(node -p "crypto.randomUUID()"); STAY=$PENDING; reserve 2030-06-01 2030-06-05
CHANGED=$(node -p "crypto.randomUUID()"); STAY=$CHANGED; reserve 2030-06-10 2030-06-12
reservation /confirm
change 2030-06-20 2030-06-22
```

Stop the resource `Availability` in the dashboard, or with the Aspire CLI that the build downloads (in Git Bash type
`dnx.cmd`):

```bash
dnx aspire.cli@17.0.2 --yes -- resource Availability stop
```

```bash
STAY=$(node -p "crypto.randomUUID()"); reserve 2030-06-14 2030-06-16    # 500, after about 10 seconds; nothing is stored
STAY=$PENDING; reservation /confirm                                      # 500; the reservation stays Pending
STAY=$CHANGED; reservation /withdraw-change                              # 200
STAY=$PENDING; reservation /cancel                                       # 200
list
```

Start it again and wait until it is healthy:

```bash
dnx aspire.cli@17.0.2 --yes -- resource Availability start
```

```bash
free 2030-06-01 2030-06-05        # the room of the cancelled reservation is in the list
free 2030-06-20 2030-06-22        # and the days of the withdrawn proposal are free
```

The events waited in the outbox of Reservations. Its pauses grow with the length of the outage, up to 5 minutes, so after a
long one give them time.

### The identity host is down

A service keeps its token until shortly before it expires, so for up to 30 minutes a stopped identity host changes
nothing for the calls between services. To see what happens without a token, restart Reservations, which forgets it:

```bash
STAY=$(node -p "crypto.randomUUID()"); reserve 2030-07-01 2030-07-05
dnx aspire.cli@17.0.2 --yes -- resource Reservations restart
```

Wait until Reservations is healthy again. The restarted service also has to read the keys of the identity host, which check
your token. A request for a reservation that does not exist does that, and needs no token of the service. Then stop the
identity host:

```bash
post "$RESERVATIONS/api/reservations/cancel" "$RAFAL" "{\"operationId\":\"$(operation)\",\"version\":\"00000000000000000000000000000000\",\"reservationId\":\"$(node -p 'crypto.randomUUID()')\"}"   # 404
dnx aspire.cli@17.0.2 --yes -- resource Identity stop
```

```bash
reservation /confirm              # 500, after a few seconds
list                              # roomName is null
reservation /cancel               # 200
free 2030-07-01 2030-07-05        # the room is not in the list yet: the event waits
dnx aspire.cli@17.0.2 --yes -- resource Identity start
```

Run `free` again after a while: the room is back. In the monolith the same stop changes nothing for your tokens; only a new
sign-in waits for the identity host.

### What reception does with the overdue list

`GET /api/reservations/overdue` lists reservations and proposals that were not confirmed in time. To see one, reserve and
wait 15 minutes:

```bash
STAY=$(node -p "crypto.randomUUID()"); reserve 2030-08-01 2030-08-05
# 15 minutes later, with a new token (RAFAL=$(...) as above):
get "$RESERVATIONS/api/reservations/overdue?hotelId=$HOTEL" "$RAFAL"
reservation /confirm              # 409 hold.expired
reservation /cancel               # 200, and it leaves the list
```

Instead of cancelling, reception can reserve a waiting reservation again, in one command. It makes a new reservation with a
new time to confirm and cancels the former one:

```bash
NEW=$(node -p "crypto.randomUUID()")
reservation /reserve-again ",\"newReservationId\":\"$NEW\""   # 200, with the version of the new reservation
```

What a failure leaves behind is in the [table of the Booking README](../../examples/BookingSystem/README.md#reserve-again).

| Entry | Claim in Availability | What helps |
|---|---|---|
| `Pending` reservation | Ended | Reserve again, or cancel. Confirming is refused as `hold.expired` |
| `Pending` reservation | Firm, because both answers were lost | Confirm again, or cancel |
| Changed period | Ended | Withdraw the change. Confirming is refused as `hold.expired`; the reservation keeps its period |
| Changed period | Firm, because both answers were lost | Confirm again, or withdraw the change: that deletes a firm claim too |

Reservations cannot see which case it is, because only Availability knows it. Confirming first is always safe.

### The three lists of reservations

Reservations has three lists. All answer with the same rows, `total` and `skip` and `take` (at most 100):

| Address | For | Order |
|---|---|---|
| `GET /api/reservations` | This walkthrough and Swagger: everything, also cancelled ones | By arrival, the oldest first |
| `GET /api/reservations/overdue` | This walkthrough and Swagger: what was not confirmed in time | By arrival |
| `GET /api/reservations/find` | The screens: one place of one hotel | By the view |

`find` needs `hotelId` and `view`, written with the capital letter. `roomId` narrows it to one room. `start` and `end`,
only together, leave the reservations with a night in that period, of their own or of the proposed one.

| `view` | Which | Order |
|---|---|---|
| `Current` | Not cancelled, departure after today | The nearest arrival first |
| `Waiting` | `Pending`, or with a proposal, whatever the days are | Those with time left first, the shortest first; then those that ran out, the last one first |
| `Past` | Cancelled, or departure today or earlier | The latest arrival first |

For a proposal, the time to confirm it counts in `Waiting`. "Today" is the day in UTC. A stay that is over and was never
confirmed is in both `Past` and `Waiting`.

`GET /api/reservations/{reservationId}` gives one row, without a list around it:

```bash
get "$RESERVATIONS/api/reservations/find?hotelId=$HOTEL&view=Waiting" "$RAFAL"
get "$RESERVATIONS/api/reservations/$STAY" "$RAFAL"
```

### Two people at the same time

When two people change one reservation at once, for example one confirms while another withdraws, only one succeeds. The
other gets `409 concurrency-conflict`, looks again and repeats. When Availability loses a race on the room, the host
retries up to three times automatically and answers with the real outcome (`200` or `409 room.not-available`). Only when
every try loses does a reservation write answer `503 operation.try-again`; retry the same operation then.

Cancelling a reservation, withdrawing or confirming a changed period and deactivating a room also free or close something
in Availability, with an event. Another guest can take the same room at that moment:

- **Monolith** handles the event inside your operation. A reservation write retries the lost race automatically and
  succeeds (returning `503 operation.try-again` only if every try loses). A room deactivation still gets
  `503 operation.try-again` with neither change stored.
- **Services:** your operation succeeds. Availability handles the event later, and the event is sent again until it
  succeeds or runs out of attempts ([outbox delivery](inbox-outbox.md#deliver-events-to-other-hosts)).

## Command or event

| In this system | Kind | Why |
|---|---|---|
| Hold, confirm and release a claim | Command | Reserving must fail when the room is not free, and the caller needs the refusal now |
| A reservation was cancelled, a period given up | Event | Reception must be able to cancel while Availability is down |
| A room was registered or deactivated | Event | RoomManagement does not care who listens |
| Room names in a list | Query | Display only; the list works without them |

Use a command when you need the answer now and a failure must stop your operation. Use an event when something has happened
and your operation must succeed also while others are down. See
[Cross-service messaging](cross-service-messaging.md#command-or-event), and
[cleaning up after a failed call](cross-service-messaging.md#clean-up-after-a-failed-call).

## Accepted trade-offs

- **Reservations and Availability know each other:** one sends commands, the other handles events of the first. No Contracts
  project references another module, so there is no circular reference.
- **No new reservations while Availability is down.**
- **A firm claim that Reservations does not know** can remain after both answers to a confirmation are lost, until reception
  acts.
- **A stay cannot be extended, shortened or shifted** as a change.
- **The setups do not behave the same in a failure.** Start with the monolith, where most of these cases cannot happen.

## What comes later

- A **saga**: the same business logic, plus a component that finishes or undoes a process.
- A **separate transaction in the monolith**, for a single call that should behave as between services.

## Users, roles and modes

The roles are `hotel-manager`, `reception`, `maintenance-planner` and `iam-administrator`, each scoped to hotels
([demo users](../development/local-setup.md#demo-data)).

| User | Role and hotel |
|---|---|
| `maria`, `ewa` | `hotel-manager` of A, of B |
| `rafal` | `reception` of A |
| `piotr` | `maintenance-planner` of A |
| `anna` | `reception` in A, `hotel-manager` in B and in a third hotel without a name and rooms |

- **Monolith:** roles are assigned in embedded IAM over `/api/iam`. The first administrator (`user:admin`) has business access in
  every hotel from the bootstrap grants of the `embedded-iam` launch profile, not from the role `iam-administrator`. A second
  administrator with only that role sees no business data and cannot assign `reception`.
- **Services, `local-roles` (default):** the settings of each service assign roles to accounts of the identity host
  (`user:<account id>`). `iam-administrator` grants nothing there.
- **Services, `claims-roles`:** roles come from the token as `role;hotel=<id>,<id>`. A claim without a hotel gives nothing.
  Tokens of the identity host carry no roles, so a person who signs in there has no access
  ([modes of the services](../development/local-setup.md#modes-of-the-services)).

Handlers that change hotels, rooms or maintenance are audited in both setups, and the record names the user
([Audit](audit.md#one-log-for-several-modules)).

## The mailbox

AppHost starts [Mailpit](https://mailpit.axllent.org) (`Mail`), a test mail server that accepts every message and delivers
none. Read the invitations and password links on <http://localhost:7208>. The identity host sends them by SMTP when
`Example:Smtp:Host` is set; otherwise, in Development, it writes the link to its log. Its sender (`PasswordMail.cs`) keeps
the queue in memory and uses `System.Net.Mail`. For production, keep the messages in an outbox.

## The admin console

AppHost builds the console from [`web/iam`](../../web/iam/README.md) as a container (`AdminConsole`) and serves it on
<http://localhost:7207>. The first start takes longer, because it builds the image. It signs in at the identity host as the
client `iam-admin` and manages that host only: accounts, applications, roles and events. The roles of the booking system are
not there; the monolith keeps them in its own IAM database. A user who signs in at <https://localhost:7204> without coming
from an application goes to the console (`Example:Console`). The password of `admin` is set by the demo data script.

## Other examples

- The Document event-sourcing example has a
  [walkthrough](../../examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/WALKTHROUGH.md) of its own. See also
  [Event Sourcing](event-sourcing.md).

## Constraints and failure modes

- **`401`:** the token is older than 30 minutes, or was not made for this setup. Take a new one.
- **The `token` command waits or fails:** the identity host is not running, or it limited sign-ins; wait a minute.
- **A port is taken:** run one setup at a time.

## Verification

`dotnet test tests/NEvo.Booking.Tests` runs the scenarios of both setups without Docker.

## Next steps

[Cross-service messaging](cross-service-messaging.md), [Inbox/outbox](inbox-outbox.md) and
[Choosing packages](choosing-packages.md).
