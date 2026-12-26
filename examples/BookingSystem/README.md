# Booking system

A hotel booking system whose modules run in one monolith or as microservices, with the same business logic. Start with the
[walkthrough](../../docs/usage/example-app-walkthrough.md): why to begin with the monolith, and what a split costs.

## Start

With Docker (Linux containers), a trusted local HTTPS certificate, and Node 24
([prerequisites](../../docs/development/local-setup.md#example-applications)), you can start the booking system with
either Docker Compose or .NET Aspire. Both use the same ports, so run one at a time.

### Docker Compose (UI and microservices)

From `examples/BookingSystem`:

```bash
node demo/prepare-compose.mjs          # once: exports the dev certificate and writes .env with random secrets
docker compose up --build --wait       # starts ui, identity, rooms, availability, reservations, sql and mail
node demo/demo-data.mjs microservices  # creates the demo users, hotels, rooms and coming reservations
```

Open the UI at `http://localhost:7209` and sign in with one of the demo users (`maria`, `ewa`, `rafal`, `anna`, `piotr`;
password `Booking-demo-2026`). A new `.env` needs an empty SQL volume (`docker compose down -v`) so SQL Server
initializes with the new password.

| Container | Address | Role |
|---|---|---|
| `ui` | <http://localhost:7209> | Booking UI and reverse proxy for `/api/rooms`, `/api/hotels`, `/api/availability`, `/api/maintenance`, `/api/reservations` |
| `identity` | <https://localhost:7204> | Accounts, login pages and tokens |
| `rooms` | <http://localhost:7211> | RoomManagement API and Swagger UI |
| `availability` | <http://localhost:7212> | Availability API and Swagger UI |
| `reservations` | <http://localhost:7213> | Reservations API and Swagger UI |
| `mail` | <http://localhost:7208> | Test mailbox |
| `sql` | (internal) | SQL Server 2022 with volume `booking-sql` |
| `network` | (internal) | Shared localhost network and published ports for the four .NET hosts |

### .NET Aspire (monolith or microservices)

From the repository root:

```bash
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile monolith
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile microservices
```

Run one setup at a time. Then create the demo users and rooms (Node 24):

```bash
node examples/BookingSystem/demo/demo-data.mjs monolith       # or: microservices
```

## Projects

`<Module>` is `RoomManagement`, `Availability` or `Reservations`.

| Project | Content |
|---|---|
| `NEvo.Booking.<Module>.Domain` | Aggregates and business rules |
| `NEvo.Booking.<Module>.Contracts` | Commands, events, queries and refusal codes that other modules use |
| `NEvo.Booking.<Module>` | Handlers, `DbContext` with migrations, permissions |
| `NEvo.Booking.<Module>.Api` | HTTP endpoints of the module |
| `NEvo.Booking.Hosting` | What every host needs, split or not: database, audit log, sign-in, Swagger |
| `NEvo.Booking.Monolith` | The host of all modules, with embedded IAM |
| `NEvo.Booking.<Module>.Service` | The host of one module |
| `NEvo.Booking.ServiceHosting` | What only a split needs: inbox, outbox, `/dispatch`, calls with client credentials |
| `NEvo.Booking.Identity.Api` | Accounts, login pages and tokens |
| `NEvo.Booking.AppHost`, `NEvo.Booking.ServiceDefaults` | .NET Aspire host of both setups; telemetry, health and resilience |
| `demo` | The demo data script; `demo-data.mjs token <user>` prints an access token |

Each booking host serves its Swagger UI at the root of its address
([addresses](../../docs/development/local-setup.md#example-applications)).

## Tests

```bash
dotnet test tests/NEvo.Booking.Tests
```
