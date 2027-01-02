---
id: development.local-setup
type: engineering
title: Local setup
status: current
read_when:
  - setting up the development environment
  - running the example applications
  - starting Nevo SpecFlow locally
summary: >
  Prerequisites, .NET build and test commands, running the example applications, and
  optional Nevo SpecFlow local runtime setup.
related:
  - development.testing
---

# Local setup

## Prerequisites

Install the .NET 10 SDK and run `dotnet --version` from the repository root.
CI reads [global.json](../../global.json). Its `latestPatch` policy selects the
highest installed 10.0.4xx patch at or above 10.0.405. Building the Aspire AppHost
fetches the Aspire CLI bundle, which has the dashboard and the orchestrator, through
`dnx`, so the first build needs a network connection. No installed Aspire CLI,
container engine or SQL Server is needed to build or test.
Without a SQL Server, the `Category=SqlServer` tests are skipped (see "Test").

All projects inherit `net10.0` from [Directory.Build.props](../../Directory.Build.props).
Keep package versions in [Directory.Packages.props](../../Directory.Packages.props)
and the SDK version in `global.json`. Omit local targets, versions and version overrides
even for projects outside the solution.

## Build

Run the CI sequence from the repository root for `NEvo.sln`.

```bash
dotnet restore
dotnet build --no-restore
```

## Test

```bash
dotnet test --no-build --verbosity normal
```

The `Category=SqlServer` tests of `NEvo.Iam.Tests`, `NEvo.Iam.Identity.Tests`, `NEvo.Booking.Tests` and
`NEvo.Messaging.EntityFramework.Tests` use the server named by
`NEVO_TEST_SQLSERVER`, or SQL Server LocalDB when it is installed, and are reported as skipped when there is neither. CI provides a SQL Server
service container. To run only the sign-in test of the example identity host:

```bash
dotnet test tests/NEvo.Booking.Tests --filter FullyQualifiedName~ExampleHostTests
```

See [Testing strategy](testing-strategy.md#sql-server-tests).

This runs every test project of the solution, including the SQLite relational suites
(see [test projects](testing-strategy.md#test-projects)). The solution uses
the event-sourcing project in `tests/NEvo.Ddd.EventSourcing.Tests/`. CI also
restores and builds a separate project with the same filename outside the solution.

```bash
dotnet restore tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj
dotnet build tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj --no-restore
```

## Front end

The IAM login pages and admin console are in `web/iam` and need Node 24. `NEvo.sln` builds without it: the compiled login pages are
in the repository, and no project of the solution needs the console to build. AppHost builds it in a container when it starts. See [IAM front end](iam-frontend.md#commands).

The [booking front end](booking-frontend.md#commands) is a separate Node 24 project in `examples/BookingSystem/NEvo.Booking.Ui`.
Aspire's `microservices` profile and [Docker Compose](#docker-compose) build and start the UI container (`Ui` / `ui`) at
<http://localhost:7209>. For UI development with `npm run dev` (also on port `7209`), stop the `Ui` resource in the Aspire
dashboard (or run `docker compose stop ui`) first.
For Aspire's `monolith` profile, run `npm ci` and `npm run build` in `examples/BookingSystem/NEvo.Booking.Ui` before starting
Aspire, then open <http://localhost:7210> for the same UI. With no build the monolith still runs
and shows build instructions at its root. See the [Booking README](../../examples/BookingSystem/README.md#addresses)
for existing identity databases and redirect addresses.

## Nevo SpecFlow (optional AI workflow)

Specification management, documentation discovery, and AI sessions are provided externally
by the `nevo-specflow` CLI (`@nevo/specflow`).

```bash
nevo-specflow project bootstrap   # once per fresh clone
nevo-specflow docs check          # validate docs and indexes
nevo-specflow start               # start local SpecFlow UI and Runtime API (port 4319)
```

## Example applications

For live startup, start Docker with Linux containers (verified on Linux/amd64).
Check engine access and the localhost HTTPS certificate from the repository root.

```bash
docker info
dotnet dev-certs https --check --trust
```

If needed, run `dotnet dev-certs https --trust` and accept the trust prompt.
Then start the booking system through Aspire, in one of its two setups:

```bash
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile monolith
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile microservices
```

Without `--launch-profile` it starts `monolith`. Run one setup at a time: they use the same ports.

Open the dashboard URL printed by AppHost and wait until every resource shows **Running** and
**Healthy**. AppHost builds the admin console from `web/iam` as a container, which makes the first
start slower. Initial probes can fail while the databases are being created.

| Setup | Hosts and their databases |
|---|---|
| both | `Identity` (`IdentitySql`), `AdminConsole`, `Mail` (a test mailbox), `sql` (SQL Server 2022 with a persistent volume) |
| `monolith` | `Monolith` (`BookingSql`; its IAM database is a SQLite file in the project folder; serves the built UI at `7210`) |
| `microservices` | `RoomManagement`, `Availability` and `Reservations`, each with its own database (`<module>Sql`), and `Ui` (Nginx serving the built UI at `7209`) |

In `microservices` AppHost also generates the client secrets with which `RoomManagement` and
`Reservations` call other services, and keeps them in its user secrets.

| Address | What answers |
|---|---|
| <http://localhost:7209> | Booking UI (Aspire `microservices`, Docker Compose, or `npm run dev` in `examples/BookingSystem/NEvo.Booking.Ui` after stopping `Ui` / `ui`) |
| <https://localhost:7204/health> | Identity; it also serves `/.well-known/openid-configuration` |
| <http://localhost:7210/health> | Monolith (Aspire `monolith` only; also serves the Booking UI at `/`) |
| <http://localhost:7211/health> | RoomManagement |
| <http://localhost:7212/health> | Availability |
| <http://localhost:7213/health> | Reservations |
| <http://localhost:7207> | Admin console of the identity host (Aspire only) |
| <http://localhost:7208> | Test mailbox |

In Development each booking host serves its Swagger UI at `/api/swagger`, and the three services redirect their roots there. In other
environments there is none ([addresses](../usage/api-addresses.md)). The solution builds
Documents.Api (`examples/EventSourcing`), but AppHost does not launch it.

### Docker Compose

To run the booking UI together with the three services, identity host, SQL Server and test mailbox in containers without
starting Aspire, run from `examples/BookingSystem` (with Docker, the trusted development certificate and Node 24):

```bash
node demo/prepare-compose.mjs          # once: exports ./cert/localhost.pem and writes ./.env
docker compose up --build --wait       # waits until every container is healthy
node demo/demo-data.mjs microservices  # creates the demo users, hotels, rooms and coming reservations
```

Aspire and Docker Compose use the same ports (7204, 7208, 7211–7213; and 7209 with `npm run dev`), so run one at a time.
All Compose ports bind to `127.0.0.1` only.

| Container | What it runs |
|---|---|
| `network` | Shared localhost network and published ports (`7204`, `7211`–`7213`) for the four .NET hosts |
| `sql` | SQL Server 2022 with a persistent volume (`booking-sql`) |
| `mail` | Test mailbox (`http://localhost:7208`) |
| `identity` | `NEvo.Booking.Identity.Api` (`https://localhost:7204`) |
| `rooms`, `availability`, `reservations` | The three booking services (`7211`–`7213`) with `local-roles` |
| `ui` | Nginx serving the booking UI (`http://localhost:7209`), `/config.json` and reverse proxy for `/api/room-management`, `/api/availability`, `/api/reservations` |

`prepare-compose.mjs` writes random passwords and client secrets to `.env` once and keeps existing files; both `cert/`
and `.env` are ignored by Git. Because SQL Server keeps the password it first initialized with inside its volume,
regenerating `.env` requires an empty volume (`docker compose down -v` before `up`).

Open <http://localhost:7209> and [confirm a first reservation](../../examples/BookingSystem/README.md#confirm-your-first-reservation).
You can [stop and restart individual services](../usage/example-app-walkthrough.md#stop-one-service-while-using-the-screens)
without restarting `ui`. A direct request through the proxy to a stopped service can return `502`.

### Demo data

With a setup running, and Node 24 installed, create the users, two named hotels with a few rooms, and coming reservations:

```bash
node examples/BookingSystem/demo/demo-data.mjs monolith       # or: microservices
```

The script uses the same calls as a user: the administrator of the identity host creates the
accounts, each user sets a password from the mailbox and signs in, the hotel managers name their
hotels and register the rooms, and `rafal` reserves. It can be run again.

| User | Role | Hotel |
|---|---|---|
| `maria` | `hotel-manager` | A (`00000000-0000-0000-0000-00000000000a`) |
| `ewa` | `hotel-manager` | B (`00000000-0000-0000-0000-00000000000b`) |
| `rafal` | `reception` | A |
| `piotr` | `maintenance-planner` | A |
| `anna` | `reception` in A, `hotel-manager` in the two others | A, B and C (`00000000-0000-0000-0000-00000000000c`) |

| Demo data | What the script makes |
|---|---|
| Hotels | "Hotel A" (rooms A 101 and A 102) and "Hotel B" (room B 201). A name that somebody changed stays. C has no name and no rooms, so that `anna` can try out giving a name and deleting a hotel |
| Reservations in hotel A, in the coming weeks | One waiting for its confirmation, one confirmed, one confirmed with a proposed period, one cancelled |

Run again, the script makes only the reservations that are missing. A waiting one counts while it has time left (15 minutes),
so a later run adds a new one. There are no past stays: the domain accepts only days after today.

Their password is `Booking-demo-2026`, and so is the one of `admin` when the script sets it. It is
for this local example only. If `admin` already has another password, set `ADMIN_PASSWORD`.
The identity host limits sign-ins per minute, so wait a minute after several runs in a row.

The IAM database of the monolith (`booking-iam.db` in its project folder) keeps the roles and the rights it was created
with. One created before `hotels.manage` existed does not get the new right: stop the setup, delete the file and run the
demo script again.

### Modes of the services

In `microservices` the services take the roles of users from `Authorization:Mode`. The default is
`local-roles`: the settings of each service assign the roles above to the accounts of the identity
host. The monolith has embedded IAM and does not read the setting.

```bash
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile microservices -- --Authorization:Mode=claims-roles
```

With `claims-roles` the roles come from the token. The identity host issues no roles, so create a
token with `dotnet user-jwts` for each service you call, **before** you start AppHost (a running
service does not load a new signing key):

```bash
dotnet user-jwts create --project examples/BookingSystem/NEvo.Booking.RoomManagement.Service --name clara \
  --audience http://localhost:7211 \
  --role "hotel-manager;hotel=00000000-0000-0000-0000-00000000000a,00000000-0000-0000-0000-00000000000b" -o token
```

`Availability` takes `--audience http://localhost:7212` and `Reservations` `http://localhost:7213`.
The command also rewrites the service's `appsettings.Development.json`; do not commit that change.
To let the demo script register the rooms in this mode, pass the RoomManagement token as
`ROOMS_TOKEN`. The script then leaves out the names of the hotels and the reservations.
