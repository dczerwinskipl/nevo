---
id: guides.example-app-walkthrough
type: product
title: ExampleApp walkthrough
status: current
summary: >
  End-to-end guide to examples/ExampleApp: the Invoice reference module in its three
  authorization modes, the identity host, cross-service dispatch with client credentials,
  and the Document event-sourcing example.
read_when:
  - running or exploring the NEvo ExampleApp end-to-end scenarios
---

# ExampleApp walkthrough

## Goal

Run `examples/ExampleApp` and exercise the Invoice reference module under claim roles,
local roles and embedded IAM, the call from one service to another, and the event-sourcing
example.

## Prerequisites

Follow [Local setup](../development/local-setup.md#example-applications): Docker with Linux
containers and a trusted local HTTPS certificate. AppHost supplies SQL Server in a
container. Without it, supply your own connection strings.

## The projects

The identity host, the AppHost and the service defaults are in `examples/BookingSystem`, the event-sourcing example is in
`examples/EventSourcing`, and ServiceA and ServiceB are in `examples/ExampleApp`.

| Project | Role |
|---|---|
| `NEvo.Booking.Identity.Api` | Accounts, login pages and tokens on [`NEvo.Iam.Identity`](../reference/packages/NEvo.Iam.Identity.md), and the management API for the admin console; creates the first administrator and the clients `web`, `iam-admin` and `servicea` |
| `NEvo.ExampleApp.ServiceA.Api` | The Invoice reference module in three modes; calls ServiceB |
| `NEvo.ExampleApp.ServiceB.Api` | Receives ServiceA's commands; only `service:servicea` may run them |
| `NEvo.EventSourcingExample.Documents.Api` | Standalone event-sourcing example; not part of the AppHost |
| `NEvo.Booking.AppHost` | .NET Aspire host for Identity, the admin console, a test mailbox, ServiceA, ServiceB and SQL Server |
| `NEvo.Booking.ServiceDefaults` | Shared telemetry, health checks and service discovery |

## Running the full set

The AppHost has one launch profile per mode (`local-roles`, the default, `claims-roles` and
`embedded-iam`):

```bash
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile embedded-iam
```

It generates the `servicea` client secret, keeps it in its user secrets and wires ServiceB
and ServiceA to the identity host. The SQL Server password is hardcoded in its `Program.cs`;
that is for local development only.

## The mailbox

AppHost starts [Mailpit](https://mailpit.axllent.org) (`Mail`), a test mail server that accepts every message and delivers
none. Read the invitations and password links on <http://localhost:7208>. The identity host sends them by SMTP when
`Example:Smtp:Host` is set; otherwise, in Development, it writes the link to its log. Its sender
(`PasswordMail.cs`) keeps the queue in memory and uses `System.Net.Mail`. For production, keep the messages in an outbox.

## The admin console

AppHost builds the console from [`web/iam`](../../web/iam/README.md) as a container
(`AdminConsole`) and serves it on <http://localhost:7207>. The first start takes longer, because
it builds the image. The console is a separate application: it signs in at the identity host as
the client `iam-admin` and calls its API. Set the password of `admin` first
([The administrator signs in](../../examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api/WALKTHROUGH.md#2-the-administrator-signs-in)).

It manages the identity host only: accounts, applications, roles and events. The accountant's
role is not there, because in `embedded-iam` ServiceA has its own IAM database; manage that one
over ServiceA's `/iam`.

A user who signs in at <https://localhost:7204> without coming from an application goes to the
console (`Example:Console`).

## The Invoice reference module

An accountant may read invoices of companies A and B, create and update in A, approve in B
(up to a limit) and delete nothing. The handlers are the same in every mode; only the
composition differs (`Invoicing/InvoicingServiceCollectionExtensions.cs`).

| Mode (`Authorization:Mode`) | Where access comes from | Trusted issuer |
|---|---|---|
| `claims-roles` | `role` claims, each with its own scope | `dotnet user-jwts` |
| `local-roles` | Configuration, by the token's `sub` | `dotnet user-jwts`, optionally also the identity host |
| `embedded-iam` | ServiceA's IAM database (a SQLite file), managed over `/iam` | The identity host |

The commands, in order, are in
[ServiceA's WALKTHROUGH.md](../../examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api/WALKTHROUGH.md):
creating tokens for the first two modes; for `embedded-iam` the first sign-in of `admin`, the
accountant's account, the assignment, a refused over-delegation and the calls. In that file,
read the audit log with `GET /iam/audit?take=100` (`take` is required).

What to expect in every mode:

- an invoice that is absent or not visible gives the same `404`;
- a missing grant gives `403`;
- no token or an invalid one gives `401`.

`tests/NEvo.ExampleApp.Tests` runs this scenario in all three modes from the real launch
profiles, with real JWT validation and, for embedded IAM, the identity host in process.

## Cross-service dispatch

`POST /api/world` on ServiceA sends a `ServiceBCommand` to ServiceB's
`/api/messages/dispatch`. ServiceA authenticates as itself with a client-credentials token
of the identity host, never with the caller's token. ServiceB requires a token (`401`) and
the permission `serviceb.commands.run`, which its configuration gives only to
`service:servicea` (a user's token gets `403`).

This needs the identity host and a shared secret in every mode of ServiceA. AppHost supplies
both; otherwise see
[Calling ServiceB](../../examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api/WALKTHROUGH.md#calling-serviceb).

## The Document event-sourcing example

It has its own permission (`documents.approve`), its own two authorization modes and no
dependency on the other projects:

```bash
dotnet run --project examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api --launch-profile local-roles
```

Create the tokens first, as its
[WALKTHROUGH.md](../../examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/WALKTHROUGH.md)
describes. See also [Event Sourcing](event-sourcing.md).

## Constraints and failure modes

- **Startup fails with "'Authorization:Mode' must be ...":** use a launch profile or set
  `Authorization__Mode`.
- **`401` in `claims-roles` or `local-roles`:** the token is not signed by that host's
  `user-jwts` key; create it from the host's project folder before starting the host.
- **`403` on everything in `claims-roles`:** the `role` claim must carry the scope, for
  example `accountant;company=<id>`. A bare role grants nothing on a scoped permission.
- **`403` on `/iam` outside Development:** the session has no MFA
  ([IAM security and deployment](iam-security-and-deployment.md)).
- **Inbox with embedded IAM:** ServiceA's inbox is in the business database and takes no part in
  IAM transactions, so IAM commands are not deduplicated
  ([Several databases in one host](inbox-outbox.md#several-databases-in-one-host)).

## Verification

`dotnet test tests/NEvo.ExampleApp.Tests` runs the scenarios without Docker. `dotnet test tests/NEvo.Booking.Tests` checks the
identity host.

## Next steps

[Authorization](authorization.md) and [Choosing packages](choosing-packages.md).
