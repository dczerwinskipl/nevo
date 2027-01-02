---
id: development.booking-frontend
type: engineering
title: Booking example front end
status: current
scope: web
area: web
read_when:
  - changing the screens of the booking system example
  - adding a feature, a screen or an operation to examples/BookingSystem/NEvo.Booking.Ui
  - adding a panel, a step of a panel or an action at its bottom
  - running the booking UI
summary: >
  Conventions of the front end in examples/BookingSystem/NEvo.Booking.Ui: commands, features, allowed directions between them,
  the list with a panel and its addresses, and the bar of actions.
related:
  - development.react-code
  - development.ui-design
  - development.nevo-ui
  - development.iam-frontend
---

# Booking example front end

`examples/BookingSystem/NEvo.Booking.Ui` has the screens of the booking system for reception and hotel managers. It is a project of its
own: it takes the packed Nevo UI and HTTP client from `web/iam/vendor` and copies the small parts it shares with the console
(sign-in, configuration, languages, theme, page frame). [React code](react-code.md) has the rules for every front end; this
document has what they mean here. [Application modules](../usage/application-modules.md) says what of a module of the
backend belongs where in this front end, and how its screens are hosted.

## Commands

Run in `examples/BookingSystem/NEvo.Booking.Ui`, with Node 24:

```bash
npm ci
npm run dev            # http://localhost:7209
npm run typecheck
npm test               # also the allowed dependencies between features
npm run lint
npm run build          # into dist
```

`npm run dev` needs the booking system: start it with the `microservices` setup of
[Aspire](local-setup.md#example-applications) (and stop the `Ui` resource in the Aspire dashboard first, because both use
port `7209`) or with [Docker Compose](local-setup.md#docker-compose) (after `docker compose stop ui`), and create the users
with the demo script. The development server passes
`/api/…` on by module prefix to RoomManagement (7211: `room-management`), Availability (7212: `availability`) and
Reservations (7213: `reservations`), so the browser asks one address ([addresses](../usage/api-addresses.md)). The identity host is `https://localhost:7204`, or `IDENTITY_URL` in
`.env.local`. Sign in as `maria`, `ewa`, `rafal`, `anna` or `piotr`; `anna` has several hotels.

## Features and directions

```text
app/            start, routes, navigation, the chosen hotel and what the user may see
features/       reservations, rooms, hotels
shared/         sign-in, configuration, requests, languages, theme, page frame, list with panel, rights as plain functions
test-support/   the whole application for tests; the application does not import it
```

| Feature | Operations |
| --- | --- |
| `reservations` | `list`, `details`, `calendar`, `reserve` (choose a room, summary), `confirm`, `cancel`, `change-dates`, `withdraw-change`, `reserve-again` |
| `rooms` | `list`, `details`, `add`, `change`, `take-out-of-use` |
| `hotels` | `list`, `details`, `add`, `name`, `delete` |

`app` may import the features' `index.ts` and read models; only `router.tsx` and `messages.ts` import pages and texts. A
feature can read another one's `read-model`. For example, Rooms shows current stays from Reservations.
Screens do not import another feature's screens, and read models do not import one another. `shared` knows no
feature. Between the operations of one feature there are directions too: `list` opens panels, the panel of an entity
(`details`) puts the operations into its bar, no operation imports another, and the
files directly in a feature import none. Some names belong to one place:

| Only | names |
| --- | --- |
| `shared/panel/nevo` | the stack and the provider of the panel of Nevo UI |
| `shared/step`, and the sign-in in `shared/session.ts` | `sessionStorage` |
| `shared/api/answer.ts` | the status and the `nevoCode` of an answer |

[`architecture/rules.ts`](../../examples/BookingSystem/NEvo.Booking.Ui/architecture/rules.ts) has all of this, and `npm test` checks
it. `npm run lint` refuses an assertion `as never` or through `unknown`.

A short message after a done action is `useNotify()` of `shared/notify.tsx`; never for a failure.

A failure that comes after its panel was left stands above the list. A hook of an action uses `useStepOutcome` of
`shared/step` (and `useOperation`): call `press()` when the button is pressed to get `left()` and `overtaken()` guards.
While the step is open, the outcome stays in the step store in memory so a layout rebuild keeps the running state and
answer; after the step was left, a non-done answer calls `tell` of `useFailures()`. Do not ask whether the component is
still there: a phone keeps the former step for a moment, and another layout builds the panel again. A new failure takes a
scrolled list back to its top, on a phone once the list is on the screen again (`useShowNewFailure`); a screen does
nothing for it.

A late answer changes the address only when its step was not left. This also holds for a "Try again" that only reads:
it takes its own `press()`. When another action was pressed meanwhile (`overtaken()`), the reading changes neither the
message nor the address.

**An action** has its request in the feature's `api.ts` and its sequence in a hook of its operation folder. Each feature
maps `Answer` to its refusal kinds (`hotelRefusal.ts`, `roomRefusal.ts`, `reservationRefusal.ts`) and keeps in-memory
step outcome in its step hook (`hotelStep.ts`, `roomStep.ts`, `reservationStep.tsx`).

**A write** is an `Operation` in the `operations.ts` of its folder: a name and the request. A hook of an operation runs it
with `useOperation`, which gives an `Answer` of `shared/api/answer.ts`, the one reader: `done` with the new version,
`conflict`, `refused` with its code, `gone`, `forbidden`, `too-old` or `unknown`. An ended sign-in (401) is no answer:
the application signs in again. Every write names its `hotelId`, and a change names the version the user had seen.

Its identity is a UUIDv7 (`shared/api/operation.ts`), made with the time of the server from the access token. While an
operation has no answer, the same contents go again with the same identity and the same old version; other contents are a
new operation.

## What the tab keeps

`shared/step` keeps, for each step of a panel, the draft of its form, the operation without an answer and a note for the
step that opens next. It is in `sessionStorage`, for one signed-in user of one application, for 24 hours; it holds no
credential and nothing that was read. It goes when the operation is done, the message is closed, the panel is left or the
user signs out.

- A form reads and writes its draft with `useStepDraft`, and keeps only what the user entered, with the version they had
  seen. A draft is there after a reload and after a sign-in.
- After a reload nothing is sent by itself. `useRecovery` says that the result is not known, above the content of the
  step (`RecoveryNotice`). It also says it when the panel was built again or another step of it was visited, once the
  panel's own message about the press is gone. What the message has said is in the store, in memory only.
- "Try again" repeats what was sent, under the name of the button that sent it, and makes no new identity: an operation
  older than 24 hours is not sent, and the step says that it can no longer be found out. A screen has one `Operation`
  for each button, also when two of them post to the same address.
- Done is told as after a press. When an operation was repeated, by "Try again" or by its own button, and the version
  that is then read is another one, the step says that it was changed since. A hook of an action tells both with
  `tellDone`.
- What "Try again" did not do is told as after a press too. Every `RecoverableOperation` has `lost`, the failure of its
  button, made at the press: it stands above the list when the step was left, also for no answer and for too old, and
  when the panel has nowhere to say a refusal (no `failed`).
- A draft or an operation of a room names its hotel. When another one is chosen by then, the panel changes to it
  (`useContentHotel`); only a hotel that cannot be chosen is a lost right.
- A step that is left no longer counts as sending, so the same step opened again can send other contents. A late answer
  of the former one writes no draft.
- A draft whose entity the user may no longer read or change, or that is not there, shows only what was typed
  (`KeptEntries`), and its step stays open although the place is not the user's any more, also when no right is left. An
  operation that may still be repeated is named above it.
- A test reloads by opening the application again (`test-support/application.ts`).

**Reserve room** posts the room, hotel and days with an id chosen on the first press (`reservations/reserve/useReserveRoom.tsx`),
owned by the step store so a retry keeps the id even across a layout change or reload. Leaving the summary or changing
the choice ends that attempt. A late success refreshes the original hotel and shows a notification. Arrival state and
refusals travel via the step store (`setNote` for the persisted `'held'` note without backend data, and `setNextOutcome`
in memory for the room name or refusal).

**Change dates** stays open until the user leaves it, and keeps the chosen days in the step store (`useStepDraft` with
`keptDaysOf`), along with the version seen when they were chosen. `useHoldNewDates` tracks the reservation version in
the step store: after a change by somebody else it reads the room's nights and whether the room is free again, and the
same "Hold new dates" confirms anew. `datesStepOf` says whether days can be sent now, not now (a proposal waits) or
never (cancelled, ended, time ran out); then the days are written out and the step says why, also when it was opened by
its address. It never reads before sending and never infers success from a background read (N3): after a lost answer,
pressing again with the same days replays the same operation, while other days send a new operation that conflicts on
the version (K8). When the step opened from the panel, going back is `router.history.back()` (`fromPanel` in
`shared/history.ts`), and the arrival outcome travels through the step store.

**An action on a reservation** (`confirm`, `cancel`, `withdraw-change`, `reserve-again`) sends its hotel, version and
operation identity directly without reading first (AC7). "Reserve again" is one command (`reserve-again/operations.ts`).
Pressing again after a lost answer sends the same identity and old version; `RightsOrRecovery` of `shared/step` waits
for unknown rights before offering actions or "Try again" (N8). A reading that fails after a done action is not a failed
action. `useRoomStillFree.ts` tells whether the room of a hold that ran out can be had again. Availability ends a hold a
moment after `confirmBy`, so free rooms are read again when a countdown ends, and "taken" is believed only a moment
later (`roomFree.ts`).

A page asks `useHotel()` of `shared/hotel.ts` for the chosen hotel and for what the user may do in it. `may` is
`undefined` when the service that knows did not answer: that is not the same as a missing right. A reading answered
with 403 takes its data out of the cache (`app/queries.ts`), so nothing shows what the user may no longer read.

## A list with a panel

Every place is a list, and beside it one panel. `shared/panel` has what all of them share; `shared/panel/nevo` is the
adapter to Nevo UI, and the only code that knows its panel. One `PanelProvider` stands above the pages: it opens and
closes the panel by what the address of the present page asks for, so a page that goes closes nothing the next one opens.

| Address | Panel and step | Who may open it |
| --- | --- | --- |
| `/reservations`, `/rooms`, `/hotels` | the list alone | who sees the place |
| `/reservations/new`, `/reservations/new/summary` | new reservation: choose a room, summary | who may reserve. A summary without `stayRoom` leads to the first step |
| `/reservations/{id}`, `/reservations/{id}/dates` | reservation, change of dates | `reservations.read`, and `reservations.manage` for the dates, in the hotel of the reservation |
| `/rooms/new`, `/rooms/{id}` | room | who sees Rooms |
| `/hotels/new`, `/hotels/{id}` | hotel | `hotels.manage` for all hotels, or for this hotel |

`app/paths.ts` decides who may open an address (`redirectFor`); any other leads to the start page. The tab, filters and
search of a list are parameters and stay when a panel opens. The route of a list checks them with functions of its
feature (`validateSearch`), so a wrong value is no value; components take them from `useSearch`, not from
`location.search`. Without a chosen hotel no address of Reservations is open. A new reservation has its own: `arrival`, `departure`,
`people`, `stayRoom`, which go when its panel is closed.

**The address decides which panel is open.** A list is one route and a panel a route inside it that draws nothing, so
the list is not built again. The page of the list says what the address asks for (`reservationPanelAt` and its
siblings) and gives it to `ListWithPanel`. To open, change or close a panel, navigate; do not call the panel of Nevo UI.

- A panel is made with `definePanel`: its steps, each with its heading and content. Another panel is another `key`;
  two addresses with the same key are steps of one panel. A step is named `<key>/<step>`, and what the tab keeps is
  under that name.
- Nevo UI does not say from outside which step is shown, so the adapter puts every step in a `PanelStep`: it goes on or
  back when the address does, and notices the arrow and the cross, after which the address follows.
- That a step appears or goes is no sign for anything: on a phone the former step stays for the time of the
  transition. Send and cancel nothing because of it.
- After a jump to another place, a phone draws the panel that was left once more, in the page of that place. The content
  of a panel must not depend on page-only React context; step state lives in `shared/step` above the pages.
- The content of a panel is a `PanelBody`, with its `ActionBar` as `bar`.

**A panel of another hotel.** The hotel is not in the address. A panel that learns the hotel of its content asks
`useContentHotel(hotelId)` and shows nothing of the content until it answers `shown`: the application changes to that
hotel and leaves the panel open. `not-here` means the hotel cannot be chosen. While the chosen hotel gives no right to
reservations, the list behind the panel is neither read nor shown (`reservations/list/ListToCome.tsx`); an unknown right
is not a missing one. A room is different: one that the chosen
hotel does not have is not there, and the hotel stays.

**"Try again" of a reading in a panel** is `RetryButton` of `shared/panel`, so that the focus is not lost when its
message goes. While it is read, the heading of the panel has the focus, or the button when it stays; then
`data-panel-state`, or the heading where there is no state; after another failure the button again. It does not move once
the user has gone elsewhere. So content that is drawn anew after it must not take the focus on a timer of its own
(`takesFocus` of `UnreadState`).

A list with views has them as tabs made with `ViewTabs` of `shared/page`: on a phone, once the tabs have scrolled
away, the name of the present view floats between the floating buttons and opens the others.

## Phone or a panel beside the list

A window below 730 px is a phone; from 730 px a panel stands beside the list. Do not ask `supportsSplit` of
`useWorkspaceCapabilities()`: it changes only at 840 px. A component asks one of two things:

| Component | Asks | Why |
| --- | --- | --- |
| only in a panel (`ActionBar`, `PanelBody`, `PanelHeading`, `StayView`) | `useWorkspaceLayout().mode` of Nevo UI | it is the layout that is on the screen |
| in a list, or in a list and a panel (`ReservationRow`, `ListFilters`, `PanelRow`, `StayCalendar`, the short names of `ViewTabs`) | `usePhoneWindow()` of `shared/page` | without a panel `mode` stays `stacked` up to 839 px, so the list would change its form when a panel opens |

The floating name of the view in `ViewTabs` is the exception in a list: it asks `mode`, because it stands between the
floating buttons of Nevo UI, and these follow the layout. So a list scrolled down without a panel still has them, and the
name, up to 839 px.

In a test, `wideWindow(width)` sets the width of the window.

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
