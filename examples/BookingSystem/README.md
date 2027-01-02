# Booking system

A hotel booking system whose modules run in one monolith or as microservices, with the same business logic. Start with the
[walkthrough](../../docs/usage/example-app-walkthrough.md): why to begin with the monolith, and what a split costs.

## Start

With Docker (Linux containers), the .NET 10 SDK, a trusted development certificate (`dotnet dev-certs https --trust`) and Node 24
([prerequisites](../../docs/development/local-setup.md#example-applications)), you can start the booking system with
either Docker Compose or .NET Aspire. Both use the same ports, so run one at a time.

### Docker Compose (UI and microservices)

From `examples/BookingSystem`:

```bash
node demo/prepare-compose.mjs          # once: exports the dev certificate and writes .env with random secrets
docker compose up --build --wait       # starts ui, identity, rooms, availability, reservations, sql and mail
node demo/demo-data.mjs microservices  # creates the demo users, hotels, rooms and coming reservations
```

#### Confirm your first reservation

1. Open <http://localhost:7209> and sign in as `rafal` with `Booking-demo-2026`. He works at reception in Hotel A.
2. In **Reservations**, choose **Add reservation** (+). Keep the suggested one-night stay for one person.
   If both rooms are taken, pick two consecutive future days for arrival and departure.
3. Select a free room. Check the room and dates in **Summary**, then choose **Reserve room**.
4. The room is only held. While the timer runs, choose **Confirm reservation**. Look for **Confirmed** in the panel.

Sign out and use the same password with `maria` to manage **Rooms** in Hotel A or `anna` to switch hotels.
`piotr` plans maintenance and `ewa` manages Hotel B.

Keep the generated `.env` with its SQL volume. If you need fresh passwords and can discard all demo data,
`docker compose down -v` removes the volume before you regenerate `.env`.

| Container | Address | Role |
|---|---|---|
| `ui` | <http://localhost:7209> | Booking UI and reverse proxy for `/api/room-management`, `/api/availability`, `/api/reservations` |
| `identity` | <https://localhost:7204> | Accounts, login pages and tokens |
| `rooms` | <http://localhost:7211> | RoomManagement API and Swagger UI |
| `availability` | <http://localhost:7212> | Availability API and Swagger UI |
| `reservations` | <http://localhost:7213> | Reservations API and Swagger UI |
| `mail` | <http://localhost:7208> | Test mailbox |
| `sql` | (internal) | SQL Server 2022 with volume `booking-sql` |
| `network` | (internal) | Shared localhost network and published ports for the four .NET hosts |

### .NET Aspire (monolith or microservices)

For the monolith UI, run `npm ci` and `npm run build` in `examples/BookingSystem/NEvo.Booking.Ui` before starting Aspire.
Development reads `../NEvo.Booking.Ui/dist` relative to the monolith project. Publishing the monolith copies that build into
`ui` beside the host when present. Override `Ui:Path` to serve another folder relative to the content root or an
absolute path. Without a build the API still runs and the root shows build instructions.

From the repository root:

```bash
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile monolith
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile microservices
```

Run one setup at a time. The `microservices` profile also builds and starts the `Ui` container at <http://localhost:7209>;
the `monolith` profile serves the built UI from the monolith at <http://localhost:7210>. In another terminal, seed the
matching setup (Node 24):

```bash
node examples/BookingSystem/demo/demo-data.mjs monolith       # or: microservices
```

For UI development with `npm run dev` (also on port `7209`), use the `microservices` profile, stop the `Ui` resource in the
Aspire dashboard first, and [start Vite](../../docs/development/booking-frontend.md#commands).
Open <http://localhost:7210> for the monolith or <http://localhost:7209> for microservices and follow
[the same reservation steps](#confirm-your-first-reservation) at that address.

## Projects

`<Module>` is `RoomManagement`, `Availability` or `Reservations`.

| Project | Content |
|---|---|
| `NEvo.Booking.<Module>.Domain` | Aggregates and business rules |
| `NEvo.Booking.<Module>.Contracts` | Commands, events, queries and refusal codes that other modules use |
| `NEvo.Booking.<Module>` | `Authorization/`, `UseCases/` with one file for each operation, `Integration/` for the events of and for other modules, `Persistence/` with the `DbContext` and its migrations |
| `NEvo.Booking.<Module>.Api` | HTTP endpoints of the module |
| `NEvo.Booking.Hosting` | What every host needs, split or not: database, host operations store, audit log, sign-in, Swagger |
| `NEvo.Booking.Monolith` | The host of all modules, with embedded IAM |
| `NEvo.Booking.<Module>.Service` | The host of one module |
| `NEvo.Booking.ServiceHosting` | What only a split needs: inbox, outbox, `/internal/messages/dispatch`, calls with client credentials |
| `NEvo.Booking.Identity.Api` | Accounts, login pages and tokens |
| `NEvo.Booking.AppHost`, `NEvo.Booking.ServiceDefaults` | .NET Aspire host of both setups; telemetry, health and resilience |
| `NEvo.Booking.Ui` | React front end (served by `NEvo.Booking.Monolith` or by the `ui` Nginx image) |
| `demo` | The demo data script; `demo-data.mjs token <user>` prints an access token |

## How the modules differ

The modules are laid out the same way, and each shows something else on purpose.

| Module | Style | Audit |
|---|---|---|
| `RoomManagement` | Without `NEvo.Ddd`: plain entities, `Guid` ids and a `Refusal` of its own. It shows that a module needs none of it | Every change of a room or a hotel |
| `Availability` | Aggregate `Room` with typed ids and domain events | Every change of maintenance, written by a handler of its domain events, [`MaintenanceAuditTrail`](NEvo.Booking.Availability/UseCases/MaintenanceAuditTrail.cs). The claims of Reservations are not audited |
| `Reservations` | Aggregate `Reservation` with typed ids and domain events, some of which become integration events | None: a decision of the example |

A command of maintenance is the one place where a handler asks for the permission itself. The command names a room or a
maintenance and no hotel, so the pipeline can only say whether the user may manage maintenance anywhere. The handler then reads
the room through the permission, which answers `404` for a room of another hotel.

The rule "overdue" is written once, in the domain of Reservations, as an expression. The database filters and pages the list by
it. For that the times to confirm are stored in UTC.

## Addresses

The API follows one [convention](../../docs/usage/api-addresses.md), the same in both deployments:
`/api/room-management`, `/api/availability`, `/api/reservations`, and `/api/iam` for IAM. `/health` and `/alive` are at
every host. In Development each booking host serves its Swagger UI at `/api/swagger`, for example
<http://localhost:7210/api/swagger>. Only the three services redirect their roots there.

Messages between the services go to `/internal/messages/dispatch` of RoomManagement and Availability. The monolith has no
such endpoint. A hybrid deployment, with several modules in a host that also receives messages,
[switches it on](../../docs/usage/cross-service-messaging.md#a-host-with-several-modules) with one call.

The admin console that AppHost starts is set to `/api/iam`.

**A setup from before these addresses** keeps its identity database, and the setup of the identity host never changes a client
that exists. Signing in from Swagger and the demo data script then fail on the redirect address. When you can discard the
demo data, start with an empty database: `docker compose down -v`, or for Aspire remove the SQL Server volume. Compose has
no admin console, so there this is the practical way.

With Aspire you can keep the database. Sign in to the admin console (<http://localhost:7207>) as `admin` and change the
redirect addresses of the application `web`. What you save replaces the whole list, so enter all four together:

```text
http://localhost:7210/api/swagger/oauth2-redirect.html
http://localhost:7211/api/swagger/oauth2-redirect.html
http://localhost:7212/api/swagger/oauth2-redirect.html
http://localhost:7213/api/swagger/oauth2-redirect.html
```

If the existing `booking` client only knows port 7209, it also needs the monolith's sign-in and sign-out addresses.
The console edits only sign-in redirects. For the stock demo client, sign users out, delete that client in the console
and restart the identity host to register it again from Development settings. This invalidates existing client grants.
Check that both `http://localhost:7209` and `http://localhost:7210` have `/callback` for sign-in and `/signed-out` for sign-out.

## Reserve again

`POST /api/reservations/reserve-again` takes `hotelId`, `reservationId`, `newReservationId`, `version` and
`operationId`. It makes a new reservation of the same room and days, with a new time to confirm, and cancels the former
one. The former one must wait for its confirmation and have no proposed dates (`409 reservation.not-waiting`). While its
hold is still valid the room is not available, so the command cannot make a hold longer. The answer has the version of the
new reservation.

In Reservations both changes are stored or neither. The two modules are **not** changed atomically between services:
Availability gets the hold before the commit and the cancellation by an event after it. In the monolith they share one
transaction.

"Ends by itself" means that nobody releases the hold and Availability stops counting it after the time to confirm, at most
15 minutes after it was made (`Reservations:TimeToConfirm`).

| What fails | Reservations | Availability, services: state, who releases, by when | Availability, monolith |
|---|---|---|---|
| The version is outdated | Nothing changes | Not asked, nothing to release | The same |
| The room is taken, out of use or unknown | Nothing changes | No new hold | The same |
| Availability cannot be reached | Nothing changes | No new hold | Cannot happen |
| Availability holds the room, and its answer is lost or does not come | Nothing changes | A hold. Reservations releases it at once (at most 5 seconds for the call). If that fails too, it ends by itself | Cannot happen |
| An error after the hold that the handler sees | Nothing changes | A hold. Reservations releases it at once. If that fails, it ends by itself | Rolled back |
| An error after the handler, before the commit | Nothing changes | A hold that nobody releases; it ends by itself | Rolled back |
| The process stops after the hold | Nothing changes | A hold that nobody releases; it ends by itself | Rolled back |
| The result of the commit is not known | Both changes or neither | Committed: the hold of the new reservation, until its time to confirm. Not committed: a hold that ends by itself | As Reservations |
| Done, and the answer to the user is lost | Both changes | The hold of the new reservation, until its time to confirm | The same |
| Done, and the event about the former reservation arrives late | Both changes | The former hold has ended already and does not block. The outbox delivers the event later, and Availability then removes the former claim | Arrives with the commit |

To try again, send the same command with the same ids. A command that was done is answered as done, and no third
reservation is made.

## Known limitations

In the microservices deployment, if a reservation or date-change attempt fails after Availability has already placed a hold and its cleanup release does not run, each subsequent attempt creates its own hold:

- Retrying the same reservation for the **identical days** succeeds immediately, because Availability permits open holds of the same reservation for identical days to coexist.
- Retrying with **different days that overlap** the left-over hold is temporarily refused (`room.not-available`) until that hold expires (`TimeToConfirm`).
- The same holds for "Reserve again" with **another `newReservationId`**. The screens keep the command while the tab is open, so pressing again sends the same ids. After a reload they make new ones, and the room can count as taken until the left-over hold expires.

## Tests

```bash
dotnet test tests/NEvo.Booking.Tests
```
