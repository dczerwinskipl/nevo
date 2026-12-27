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
  and the made-up data with which states that are hard to reach can be looked at.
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
made-up.ts      states to look at, in the development server only
```

`app` may import the features' `index.ts` and read models; only `router.tsx` and `messages.ts` import pages and texts. A
feature takes another one's data from its `read-model`; no direction between features exists yet. `shared` knows no
feature. [`architecture/rules.ts`](../../examples/BookingSystem/web/architecture/rules.ts) has the lists, and `npm test`
checks them.

A page asks `useHotel()` of `shared/hotel.ts` for the chosen hotel and for what the user may do in it. `may` is
`undefined` when the service that knows did not answer: that is not the same as a missing right.

## Made-up data

`made-up.ts` is the only file that invents data. The rule:

- **Without a chosen state everything is real:** the rights of the user (R1 to R3), the hotels (R4) and the free rooms
  come from the services.
- `made-up.ts` **only answers for a state that somebody chose** with `?state=…`, so that states which are hard to reach
  can be looked at and accepted. It works in the development server only (`npm run dev`); the built application ignores
  `?state=…` and does not contain the made-up answers.
- A later Task may invent data while its screens wait for acceptance, in the shapes of the contracts and reached through a
  read model or `api.ts`, so that connecting the API changes no component. When it is finished, only its states are left.
- The Task `whole-application-check` deletes the file.

### States to look at

Open any address with `?state=…`. The choice is kept in the browser until another one, and `state` leaves the address
once it is applied.

| `state` | What is seen |
| --- | --- |
| `rooms-rights-unknown` | without Rooms and Hotels, with the line about the rights; names of hotels are missing |
| `availability-rights-unknown`, `reservations-rights-unknown` | all places, nothing else changes yet |
| `rights-unknown` | "Your rights could not be checked" |
| `names-unreadable` | hotels by the end of their id |
| `long-names` | the real hotels with very long names |
| `no-hotels`, `no-hotels-reception` | a right for all hotels and no hotel, with and without the right to name one |
| `hotels-unreadable` | "Could not load the hotels" |
| `loading` | before the rights are read |
| `normal` | the real answers again |
