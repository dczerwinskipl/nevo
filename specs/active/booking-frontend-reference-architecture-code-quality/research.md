# Research

The state of the Booking front end on 2026-12-31, commit `9f040627`, after the DDD refactoring of the backend. Paths without a root are in
`examples/BookingSystem/web`.

## Questions

1. Which observations of the previous audit are still true?
2. What did the audit not mention?
3. What does the backend offer today for versions, repetition and "Reserve again"?
4. What can the installed Nevo UI do for a panel that follows the address?
5. What would automatic checks of the React rules find?
6. What does the monolith need to serve the UI?

## Sources

- The code of `app`, `features`, `shared` and `architecture`; `NEvo.Booking.Reservations`, `NEvo.Booking.RoomManagement` and their domains.
- The type definitions of the vendored `@nevo/ui` package.
- `development.react-code`, `development.booking-frontend`, `development.nevo-ui`, `development.ui-design`.
- The archived Specifications `ui-for-booking-system-example` (accepted UX) and `update-example-app-to-real-business-case` (D1 to D17).
- Runs on this checkout: typecheck passes; `npm test` has 573 passed and 1 expected failure in 40 files, in 104 s.

## Findings

### The observations of the previous audit

All are still true. The DDD refactoring did not change the front end's part of the work.

| Id | Observation | Result | Evidence |
|---|---|---|---|
| O1 | Hooks combine several responsibilities | Confirmed | `useReservationActions`, `useHoldNewDates`, `useReservationRequest`, `useHotelChange` and `useRoomChange` each hold the request, a lock against a second press, the message, cache updates and the routing of a late answer. The first three also navigate. `useHotelChange` and `useRoomChange` are nearly the same code and return 12 and 9 members, which their callers combine in different orders |
| O2 | `reservations/details` contains several operations | Confirmed | Confirm, cancel, withdraw and "Reserve again" share one hook and one `performAction`; "Reserve again" has a different result and navigation |
| O3 | Components mix presentation, navigation, data and coordination | Confirmed | `ReservationContent` (218 lines) calls 10 hooks, derives the clock and the state, and has 2 navigations. `RoomsPage` reads the address, filters, navigates and draws rows |
| O4 | State of an operation is spread over `useState`, `useRef` and TanStack Query | Confirmed | `useReservationActions` 4 states, 2 refs and 1 mutation; `useHoldNewDates` 4, 3 and 1. The mutation is only a carrier: its own `isPending`, `error` and `data` are not used |
| O5 | The front end runs business processes | Confirmed | "Reserve again" makes, reads and cancels in the browser (`reservations/details/performAction.ts`). The id for a repetition is in a `Map` of the module, so a reload loses it, see E3 |
| O6 | Reading before a command does not protect the version the user saw | Confirmed | See [Versions](#versions-and-repetition) |
| O7 | Synchronising panel and router depends on time and order | Confirmed | See [Nevo UI](#nevo-ui) |
| O8 | Routing uses `as never`, reads the URL by hand and repeats routes | Confirmed | 21 lines with `as never` in 18 files, 17 of them for `search` or `state`. No route has `validateSearch`. The same addresses are written in `router.tsx`, `paths.ts`, `useShownHotel.ts`, `reservationPanels.ts`, `roomPanels.ts`, `hotelPanels.ts` and `useStay.ts`, partly as regular expressions |
| O9 | Errors and cached data are read differently | Confirmed, a defect | See [Defects](#defects-found-on-the-way) |
| O10 | Architecture tests do not see operations | Confirmed | `architecture/rules.ts` allows every import inside one feature. Today `list` imports `details` and `reserve`, and `details` imports `change-dates` |
| O11 | Automatic checks of React rules are missing | Confirmed | See [React rules](#react-rules) |

### Versions and repetition

- `Reservation`, `Room` and `Hotel` have a `Version` that EF Core checks when it saves. It protects two commands that run at the same moment. It
  does **not** protect the version a user has seen: a handler loads the present row and changes that.
- No read returns the version, and no command takes one.
- For reservations the UI reads and compares before it sends. A change between this read and the command is not noticed. Example: reception confirms
  the new dates they see, while a colleague has just proposed others. The others are confirmed.
- For rooms and hotels nothing is compared. The last save wins, also over a change that the user never saw.
- A command that changes nothing (the same name, confirming a confirmed reservation) writes no row, so the database check does not run for it.
- `Version` starts from the beginning for a hotel that was deleted and added again with the same id. An old number could then match by chance.
- Repeating a command after a lost answer differs: `confirm` and `withdraw-change` succeed again, `cancel` is refused with `reservation.cancelled`,
  and `change-period` can be refused with `room.not-available`, because the first proposal already holds the room. The UI therefore guesses from the
  present state whether its own command was done (`matchesUnanswered`, `matchesOwnProposal`).
- With a required version, every repetition after a lost answer would look like a conflict unless it is recognised. This is the main point the design
  has to solve.

### Nevo UI

- `useSecondaryNavigation()` can `open` and `close`; `useSecondaryStack()` can `navTo` and `back`. All are commands with a promise. There is no way to
  give the panel and step that should be shown, and the shown step cannot be read from outside.
- Booking therefore turns the address into commands and notices the arrow and the cross in `useSecondaryLeaveGuard`, a question about unsaved work.
  It waits with `setTimeout` for the move (`shared/panel/usePanelByAddress.ts`), and moves the focus after 100 ms and 300 ms
  (`useFocusAfterMove.ts`, `useArrivalAfterHold.ts`).
- Opening a stay from a room reloads the whole document (`features/rooms/edit/CurrentStays.tsx`), because on a phone the panel would close during the
  change of place. The user is signed in again and everything is read again.
- The provider has `browserHistory`, but it adds entries with the same URL. It does not fit a panel with an address of its own.

### React rules

Measured with `eslint` 10.17.0 and `eslint-plugin-react-hooks` 7.1.1, installed outside the project. The probe was checked with a known violation.

| Rule | Booking | IAM console and login |
|---|---|---|
| `rules-of-hooks` | 0 | 0 |
| `exhaustive-deps` | 12, and 3 that are switched off by a comment | 0 |
| `refs` | 22 | 0 |
| `immutability` | 10 | 0 |
| `set-state-in-effect` | 2 | 0 |
| `purity` | 1 | 0 |

Checking the IAM console needs no repair there with these rules. The last four rules are stricter ones of the same package.

### The UI in the monolith

- The front end already asks one address with relative paths and reads the identity host and client from `config.json`. Nothing in its features depends on
  the deployment.
- The Swagger UI of the monolith is at the root of its address, `http://localhost:7210` (`BookingSwaggerHosting`). The application needs that place.
- The client `booking` of the identity host accepts only the addresses of port 7209 (`NEvo.Booking.Identity.Api/appsettings.Development.json`).
- The monolith has the same endpoints as the three services, and also `/iam` and `/health`.
- `NEvo.Iam.AdminUi` is an example in this repository of a compiled application served by an ASP.NET Core host.
- `dotnet build` and `dotnet test` do not build the front end today. CI builds the image of the UI in the job `web`.
- The monolith and the services differ on purpose when something fails (D7), so the screens can show different results in the same failure.

### Create and retry flows

Added while the Specification was written, because the owner asked for an audit. What each flow does from now on is in
[Behaviour](behaviour.md#create-and-retry-flows).

| Flow | Finding | Place |
|---|---|---|
| Add a room | When the room exists already and other values were typed, a change of the room is sent without asking. A test expects this today | `features/rooms/edit/useAddRoom.ts`, `roomActions.test.ts` |
| Reserve again | When the new reservation was cancelled meanwhile, a repetition makes another one | `features/reservations/details/performAction.ts` |
| Change dates | After a lost answer, a press with other days is reported as done, although only the first days are held | `features/reservations/change-dates/proposeDates.ts` |
| Add a hotel, name a hotel, reserve | Nothing is changed or made without the user | `useAddHotel.ts`, `useSaveName.ts`, `useReserveRoom.tsx` |

### Addresses

- The business paths are written in the three `*.Api` projects and used by the UI, the .NET tests (most uses), the demo script, the proxies and the
  documents. Rooms and hotels share a module but not a prefix, and maintenance is outside `/api/availability`.
- `MapMessagesEndpoints`, `MapNevoIam` and `MapNevoIamIdentity` take a prefix. The path of the profile, `/iam/me`, is fixed in the identity project of
  Booking, which the host of `examples/IamConsole` uses too.
- The IAM console builds its address from `config.json` and a fixed `/iam` in one place (`web/iam/admin/shared/api/http.ts`). The package
  `NEvo.Iam.AdminUi` answers `config.json` with two values and has no option for a path.
- The outbox counts a 404 of a receiver as "not reached" and keeps the event.
- The sender of messages has no default path. `BaseAddress` is the whole address up to `dispatch`, and applications write `/api/messages/` into it by hand.
- Swagger is on in every environment, and the client `web` is registered with redirects at the root of each host.

### Defects found on the way

| Id | Defect | Place |
|---|---|---|
| E1 | After the right to rooms is taken away (403), rooms from the cache are still used: capacity and "out of use" in a reservation, the summary of a new reservation, and "there is no room" on Reservations. Other places hide them | `ReservationContent.tsx`, `Summary.tsx`, `ReservationsPage.tsx`, `useRoomFreeInDays.ts` |
| E2 | When "Add room" is repeated with other values, the second request is sent outside a mutation. An expired sign-in is then shown as a failure instead of signing in again | `features/rooms/edit/useAddRoom.ts:62` |
| E3 | When the answer of "Reserve again" is lost and the page is reloaded, nothing connects the two reservations any more. The new one holds the room, so the former one says that the room is not free, and it is not cancelled. Once the new hold has ended too, "Reserve again" makes one more reservation | O5 |
| E4 | The code of a refusal is read by hand in four places with an unchecked type | `writeOutcome.ts`, `holdRefusal.ts`, `roomRefusal.ts`, `hotelRefusal.ts` |
| E5 | "Reserve again" is repeated after a lost answer, and the new reservation was cancelled meanwhile: the browser silently makes another one | `reservations/details/performAction.ts`, `makeNew` |
| E6 | New dates are sent, the answer is lost, and other days are chosen and sent: the UI reports them as held, although only the first ones are | `reservations/change-dates/proposeDates.ts` |

### Input that is lost

Typed values and chosen days are only in the state of the components. A 401 of any request, a read in the background included, leaves the page for the
identity host and comes back (`app/queries.ts`, `shared/session.ts`). The address is restored, the input is not. A reload loses it too.

### What is already good and stays

- Feature slices, read models and the tested directions between features.
- Rules as functions with tests: `panelStateOf`, `offeredRooms`, `blockedNights`, `takenNights`, `stateOf`, `nameRules`.
- 573 tests, many of which run the whole application against a simulated API. They make a large refactoring possible.
- The accepted behaviour for failures, late answers, double clicks and focus. It is complicated because the requirements are, not only the code.
