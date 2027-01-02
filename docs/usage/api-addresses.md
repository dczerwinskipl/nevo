---
id: guides.api-addresses
type: product
title: Addresses of an HTTP API
status: current
summary: >
  The recommended convention for the addresses of a NEvo application: one prefix for each module, the same in a modular
  monolith and in services, Swagger and IAM under /api, and messages between hosts under /internal. With the addresses of
  the booking system example.
read_when:
  - choosing the paths of the endpoints of an application or of a new module
  - configuring a reverse proxy or gateway in front of NEvo services
  - moving a module between a monolith and a service of its own
---

# Addresses of an HTTP API

## Goal

Choose addresses that a client keeps using when a module moves from the monolith into a service of its own. This is a
recommendation, not a restriction: the framework maps your endpoints wherever you say.

## The convention

1. A business API is at `/api/<module>/<resource-or-operation>`.
2. The module name is the business capability. It is not the name of a service, a project or a controller, and not one of
   the resources it manages. Correct meaning comes before a short address.
3. Leave a segment out when the module name already names the resource: `/api/reservations/confirm`, not
   `/api/reservations/reservations/confirm`.
4. The addresses are the same in the modular monolith and in the services. A reverse proxy routes by the module prefix
   alone.
5. Swagger is at `/api/swagger`, in Development only. The management API of IAM is at `/api/iam`
   ([`MapNevoIam`](../reference/packages/NEvo.Iam.Web.md) and
   [`MapNevoIamIdentity`](../reference/packages/NEvo.Iam.Identity.md) take the prefix; their default is `/iam`).
6. Infrastructure (`/health`, `/alive`), the protocol of OAuth and OpenID Connect, and the pages for signing in are
   outside `/api`.
7. Messages between hosts go to `/internal/messages/dispatch`, the
   [default of `NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md): one endpoint for each host that takes
   part, however many modules it has. It belongs to the host, not to a module, and no proxy or gateway publishes it. A path
   under `/internal` is not a protection: require a permission that only services have.

## The booking system

The [example](example-app-walkthrough.md) follows the convention.

| Prefix | Module | Service |
|---|---|---|
| `/api/room-management` | rooms and hotels: `rooms`, `hotels`, `my-rights` | RoomManagement, 7211 |
| `/api/availability` | `free-rooms`, `maintenance`, `my-rights` | Availability, 7212 |
| `/api/reservations` | reservations, without a repeated segment | Reservations, 7213 |
| `/api/iam` | IAM: in the monolith its embedded IAM, and the identity host | identity host, 7204 |
| `/internal/messages/dispatch` | no module | RoomManagement and Availability; not the monolith |

The proxy of the built UI ([`ui.inc`](../../examples/BookingSystem/docker/ui.inc)) and the development server of Vite have
one rule for each module. The proxy answers 404 to `/internal` and to every other path under `/api`, IAM and the Swagger of
the services included: open those at the port of their host.

## Verification

[`HostAddressTests`](../../tests/NEvo.Booking.Tests/HostAddressTests.cs) compares every endpoint of every host of the
example with its list, in Development and in Production. The protocol endpoints and login pages of the identity host are not
in the lists.

## Next steps

[Application modules](application-modules.md#connection) connects a module and its screens to a host at these addresses.
[Cross-service messaging](cross-service-messaging.md), also for a
[host with several modules](cross-service-messaging.md#a-host-with-several-modules) that receives messages.
