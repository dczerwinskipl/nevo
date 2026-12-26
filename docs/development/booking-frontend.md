---
id: development.booking-frontend
type: engineering
title: Booking example front end
status: current
scope: web
area: web
read_when:
  - changing the screens of the booking system example
  - adding a feature, a screen or an operation to examples/BookingSystem/web
  - running the booking UI or opening one of its states
summary: >
  Conventions of the front end in examples/BookingSystem/web: commands, features, allowed directions between them,
  and the made-up data the screens show until the API is connected.
related:
  - development.react-code
  - development.ui-design
  - development.nevo-ui
  - development.iam-frontend
---

# Booking example front end

`examples/BookingSystem/web` has the screens of the booking system for reception and hotel managers. It is a project of its
own: it takes the packed Nevo UI and HTTP client from `web/iam/vendor` and copies the small parts it shares with the console
(sign-in, configuration, languages, theme, page frame). [React code](react-code.md) has the rules for every front end; this
document has what they mean here.

## Commands

Run in `examples/BookingSystem/web`, with Node 24:

```bash
npm ci
npm run dev            # http://localhost:7209
npm run typecheck
npm test               # also the allowed dependencies between features
npm run build          # into dist
```

`npm run dev` needs the booking system: start it with the `microservices` setup of
[Aspire](local-setup.md#example-applications) and create the users with its demo script. The development server passes
`/api/…` on by path to RoomManagement (7211: rooms, hotels), Availability (7212: availability, maintenance) and
Reservations (7213), so the browser asks one address. The identity host is `https://localhost:7204`, or `IDENTITY_URL` in
`.env.local`. Sign in as `maria`, `ewa`, `rafal`, `anna` or `piotr`; `anna` has several hotels.

## Features and directions

```text
app/            start, routes, navigation, the chosen hotel and what the user may see
features/       new-stay, reservations, rooms, hotels
shared/         sign-in, configuration, requests, languages, theme, page frame, rights as plain functions
made-up.ts      everything invented
```

`app` may import the features' `index.ts` and read models; only `router.tsx` and `messages.ts` import pages and texts. A
feature takes another one's data from its `read-model`; no direction between features exists yet. `shared` knows no
feature. [`architecture/rules.ts`](../../examples/BookingSystem/web/architecture/rules.ts) has the lists, and `npm test`
checks them.

A page asks `useHotel()` of `shared/hotel.ts` for the chosen hotel and for what the user may do in it. `may` is
`undefined` when the service that knows did not answer: that is not the same as a missing right.

## Made-up data

`made-up.ts` is the only file that invents data. It has the shapes of the contracts and is reached through the read models
and `api.ts`, so that connecting the API changes no component. It answers what the API does not have yet:

| What | Contracts | Connected by |
| --- | --- | --- |
| rights of the signed-in user, for the demo users | R1 to R3 | `connect-rights-and-hotels` |
| hotels | R4 | `connect-rights-and-hotels` |
| reservations | R6 | `connect-reservations` |

The actions (A1 to A3, reserving, confirming and the others) are added here by the Tasks that build their screens. Rooms and
free rooms come from the API. The two kinds meet in one place, `features/rooms/read-model`: from the real answer it takes
away the rooms that a made-up reservation holds in these days.

What is changed in made-up data (`changeMadeUp`) is kept in the browser: it survives a reload and a new sign-in, also of
another user, and all windows of the browser see it.

### States to look at

Open any address with `?state=…`. The choice is kept until another one, and `state` leaves the address once it is applied.

| `state` | What is seen |
| --- | --- |
| `rooms-rights-unknown` | without Rooms and Hotels, with the line about the rights; names of hotels are missing |
| `availability-rights-unknown`, `reservations-rights-unknown` | all places, nothing else changes yet |
| `rights-unknown` | "Your rights could not be checked" |
| `names-unreadable` | hotels by the end of their id |
| `long-names` | very long names of hotels |
| `no-hotels`, `no-hotels-reception` | a right for all hotels and no hotel, with and without the right to name one |
| `hotels-unreadable` | "Could not load the hotels" |
| `loading` | before the rights are read |
| `normal` | the usual answers again |
| `reset` | the usual answers and the first data |
