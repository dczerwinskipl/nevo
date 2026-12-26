# Booking system

A hotel booking system whose modules run in one monolith or as microservices, with the same business logic. Start with the
[walkthrough](../../docs/usage/example-app-walkthrough.md): why to begin with the monolith, and what a split costs.

## Start

With Docker (Linux containers) and a trusted local HTTPS certificate, from the repository root
([prerequisites](../../docs/development/local-setup.md#example-applications)):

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
