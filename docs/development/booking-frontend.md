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
  - adding a panel, a step of a panel or an action at its bottom
  - running the booking UI or opening one of its states
summary: >
  Conventions of the front end in examples/BookingSystem/web: commands, features, allowed directions between them,
  the list with a panel and its addresses, the bar of actions, and the made-up data with which states that are hard
  to reach can be looked at.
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
features/       reservations, rooms, hotels
shared/         sign-in, configuration, requests, languages, theme, page frame, list with panel, rights as plain functions
made-up.ts      states to look at, in the development server only
test-support/   the whole application for tests; the application does not import it
```

| Feature | Operations |
| --- | --- |
| `reservations` | `list`, `reserve` (choose a room, summary), `details`, `change-dates`, `calendar` (the days of a stay; knows nothing about rooms or reservations) |
| `rooms` | `list`, `edit` |
| `hotels` | `list`, `edit` |

`app` may import the features' `index.ts` and read models; only `router.tsx` and `messages.ts` import pages and texts. A
feature takes another one's data from its `read-model`; no direction between features exists yet. `shared` knows no
feature. [`architecture/rules.ts`](../../examples/BookingSystem/web/architecture/rules.ts) has the lists, and `npm test`
checks them.

A short message after a done action is `useNotify()` of `shared/notify.tsx`; never for a failure.

**An action** has its request in the feature's `api.ts` and its sequence in a hook of the operation. `hotels/edit` shows
how: `useHotelChange` has what is under way, the message and the reading afterwards; `useSaveName`, `useDeleteHotel` and
`useAddHotel` say what each answer means; `hotelRefusal.ts` turns an error of the client into that answer, by the
`nevoCode` of the problem document and then by the status.

**Reserve room** posts the room, hotel and days with an id chosen on the first press. The reservations page owns
the request (`reservations/reserve/useReserveRoom.ts`) so a retry keeps the id even across a layout change. Leaving the
summary or changing the choice ends that attempt. A late success refreshes the original hotel and shows a notification.

**An action on a reservation** reads it first (`reservations/details/performAction.ts`): when it is not what is on the
screen, nothing is sent. `useReservationActions.ts` says what each answer means for the panel; a reading that fails after
a done action is not a failed action, and a press after a lost answer that finds the action done takes it as done.
`useRoomStillFree.ts` tells whether the room of a hold that ran out can be had again. Availability ends a hold a moment
after `confirmBy`, so free rooms are read again when a countdown ends, and "taken" is believed only a moment later
(`roomFree.ts`).

A page asks `useHotel()` of `shared/hotel.ts` for the chosen hotel and for what the user may do in it. `may` is
`undefined` when the service that knows did not answer: that is not the same as a missing right.

## A list with a panel

Every place is a list, and beside it one panel. `shared/panel` has what all of them share.

| Address | Panel and step | Who may open it |
| --- | --- | --- |
| `/reservations`, `/rooms`, `/hotels` | the list alone | who sees the place |
| `/reservations/new`, `/reservations/new/summary` | new reservation: choose a room, summary | who may reserve. A summary without `stayRoom` leads to the first step |
| `/reservations/{id}`, `/reservations/{id}/dates` | reservation, change of dates | `reservations.read`, and `reservations.manage` for the dates, in the hotel of the reservation |
| `/rooms/new`, `/rooms/{id}` | room | who sees Rooms |
| `/hotels/new`, `/hotels/{id}` | hotel | `hotels.manage` for all hotels, or for this hotel |

`app/paths.ts` decides who may open an address (`redirectFor`); any other leads to the start page. The tab, filters and
search of a list are parameters and stay when a panel opens. A new reservation has its own: `arrival`, `departure`,
`people`, `stayRoom`, which go when its panel is closed.

**The address decides which panel is open.** A list is one route and a panel a route inside it that draws nothing, so
the list is not built again. The page of the list says what the address asks for (`reservationPanelAt` and its
siblings) and gives it to `ListWithPanel`. To open, change or close a panel, navigate; do not call the panel of Nevo UI.

- A panel is made with `definePanel`: its steps, each with its heading and content. Another panel is another `key`;
  two addresses with the same key are steps of one panel.
- Nevo UI does not say from outside which step is shown, so every step is in a `PanelStep`: it goes on or back when the
  address does, and `useSecondaryLeaveGuard` notices the arrow and the cross, after which the address follows.
- That a step appears or goes is no sign for anything: on a phone the former step stays for the time of the
  transition. Send and cancel nothing because of it.
- The content of a panel is a `PanelBody`, with its `ActionBar` as `bar`.

**A panel of another hotel.** The hotel is not in the address. A panel that learns the hotel of its content asks
`useContentHotel(hotelId)` and shows nothing of the content until it answers `shown`: the application changes to that
hotel and leaves the panel open. `not-here` means the hotel cannot be chosen. A room is different: one that the chosen
hotel does not have is not there, and the hotel stays.

A list with views has them as tabs made with `ViewTabs` of `shared/page`: on a phone, once the tabs have scrolled
away, the name of the present view floats between the floating buttons and opens the others.

## The bar of actions

`ActionBar` is the only place for the actions at the bottom of a panel. It takes the actions, the id of the one under
way (`busy`) and the message of a failure with the action it belongs to. It stays in the panel also without actions,
because it sends the focus on when the pressed button has gone, also when the new state is read after the answer:
`busy` ends with the answer, not with the reading. Until then the focus stays on the button (after a question, on the
one that opened it), unless the user has pressed or focused something else. The focus goes:

- to the element with `data-panel-state` in the panel, or to its heading. Mark the state with it.
- Two neighbouring actions with `half` share a row; one that is alone takes the whole row.
- A `reason` of an action stands under its button and says why it cannot be used. A button that becomes disabled
  counts as gone: the question about it closes, and the focus goes on as above.
- A `question` of an action replaces the actions, with the safe button at the lower edge; `onPress` waits for the
  answer.
- A second click of a double click does nothing: one in the same place as the click before it, while the buttons have
  changed less than 0.7 seconds ago. Screens need no protection of their own.
- On a phone it is fixed at the lower edge, because Nevo UI scrolls the whole page there.

On a phone every row that opens (`PanelRow`) has an arrow at its end. This is an exception the owner decided to
[Designing a screen](ui-design.md#lists-and-rows), for this application.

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

**Actions on a reservation** stay in the browser in the states with invented reservations, until the page is loaded
again; in every other state they go to the service, except that "Reserve room" is not sent in states with invented rooms
or hotels (`usual-rooms`, `many-rooms`, `all-hotels`, `many-hotels`, `hotel-has-rooms`, `hotel-add-failed`) and answers
`room.unknown` instead. The chosen state can have them refused. Every state of the panel has a reservation with
an address of its own, `/reservations/51000000-0000-0000-0000-00000000000N?state=reservations`, N from 1: unconfirmed;
time ran out with the room free; new dates unconfirmed; time ran out with the room taken; too late; time ran out in a
room out of use; confirmed; ended; cancelled; (10, written `…000000000010`) confirmed in a room out of use.

**States in which an action is not sent.** In `all-hotels`, `many-hotels`, `no-hotels` and the `hotel-…` states except
`hotel-rooms-unknown`, an action on a hotel stays in the browser, because the hotels or the answer are invented: the list
changes in memory until the page is loaded again. In every state with invented rooms, reservations or hotels (`usual-rooms`,
`many-rooms`, `no-rooms-in-use`, `long-names`, `room-list`, the `room-…` refusal states, the `reservation…` and `dates…`
states, and the hotel states above), an action on a room is not sent to the service either. In every other state it goes to
the service.

### States to look at

Open any address with `?state=…`. The choice is kept in the browser until another one, and `state` leaves the address
once it is applied.

| `state` | What is seen |
| --- | --- |
| `rooms-rights-unknown` | without Rooms and Hotels, with the line about the rights; names of hotels are missing |
| `availability-rights-unknown`, `reservations-rights-unknown` | all places; the lists do not change yet |
| `rights-unknown` | "Your rights could not be checked" |
| `names-unreadable` | hotels by the end of their id |
| `long-names` | the real hotels with very long names; in a new reservation rooms with names of 100 characters and two with the same name |
| `availability-rights-unknown` (in a new reservation) | "Free rooms cannot be checked now" |
| `usual-rooms`, `many-rooms` | ten rooms of the mockup, or 120, all free |
| `no-free-rooms` | no room is free |
| `no-rooms-in-use` | the hotel has no room: "Add reservation" cannot be used |
| `rooms-loading`, `rooms-slow` | free rooms that never answer, or answer after 8 seconds |
| `free-rooms-unreadable` | "Free rooms cannot be checked now" |
| `free-rooms-forbidden` | "You no longer have access to this": the right to read was taken away |
| `no-hotels`, `no-hotels-reception` | a right for all hotels and no hotel, with and without the right to name one |
| `hotels-unreadable` | "Could not load the hotels" |
| `all-hotels`, `many-hotels` | a right for all hotels, with three invented hotels or 32 with long names: "Add hotel" |
| `hotel-rooms-unknown` | the number of rooms is "Not known" |
| `hotel-save-failed`, `hotel-add-failed`, `hotel-forbidden`, `hotel-gone`, `hotel-already-named` | an action on a hotel is refused in that way; `hotel-add-failed` has a right for all hotels |
| `hotel-has-rooms` | invented hotels; deleting the one without rooms is refused because of rooms |
| `hotel-save-slow`, `hotel-save-unread` | the answer comes after 8 seconds, or the reading after it fails |
| `reservations` | invented reservations with their rooms, one out of use: a few waiting, many past and cancelled |
| `reservations-running-out` | the same, with a hold that ends 20 seconds after the page is loaded |
| `reservations-many`, `reservations-more-unreadable` | several hundred, most of them cancelled; in the second one "Show more" fails |
| `no-reservations` | every view is empty |
| `reservations-loading`, `reservations-unreadable`, `reservations-forbidden` | the list never answers, fails, or the right to read was taken away |
| `reservations-only-read` | the real reservations without the right to manage them and without any right to rooms |
| `room-names-unreadable` | invented reservations without names of rooms; the rooms cannot be read |
| `long-names` (in the reservations) | invented reservations with very long names of rooms |
| `reservation-loading`, `reservation-unreadable` | the panel of a reservation never loads, or cannot be read |
| `reservation-action-slow`, `reservation-action-failed`, `reservation-action-forbidden` | an action on a reservation answers after 8 seconds, fails, or the right was taken away |
| `reserve-arrival`, `reserve-rights` | "Reserve room" returns to the calendar, or reads previously unknown rights again (use piotr). Use `reservations` for success, `reservation-taken` for a lost room, `reservation-unread` for a hold without details, or the three action states above. |
| `reservation-changed`, `reservation-unread`, `reservation-expired` | somebody has just changed it; done but not read afterwards; confirming is refused because the time ran out |
| `reservation-taken`, `reservation-old-not-cancelled` | "Reserve again": somebody was faster, or the former reservation cannot be cancelled |
| `reservation-room-unchecked`, `reservation-nights-unreadable` | whether the room is free cannot be checked; the taken nights cannot be read |
| `dates`, `dates-over`, `dates-inactive`, `dates-taken`, `dates-pending`, `dates-slow`, `dates-unchecked`, `dates-unavailable`, `dates-failed`, `dates-refused` | changing stay dates and its proposal, expiry, availability-check and refusal states |
| `room-list`, `room-loading`, `room-refused`, `room-capacity`, `room-gone`, `room-failed` | Rooms list and forced room action refusals (name too long, invalid capacity, taken out of use meanwhile, failed) |
| `loading` | before the rights are read |
| `normal` | the real answers again |
