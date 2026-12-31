# Front-end architecture

How `examples/BookingSystem/web` is built after this Specification. The backend side is in [Design & contracts](backend.md), the reasons and the rejected
ways are in [Decisions](decisions.md). Names of files and functions are the intended ones; a Task may choose a better name, but not another responsibility.

## Overview

One idea carries the front end: **the address says what is open, one store keeps what belongs to the open step, and each operation is one folder.**

```mermaid
flowchart TB
  A[Address: typed routes, parameters] --> P[Panel adapter: opens what the address asks for]
  A --> S[Step store: draft, operation, note of the open step]
  P --> F[Panel of a feature]
  S <--> F
  F --> O[Operation: confirm, cancel, change dates ...]
  O -->|identity + version + contents| B[Backend]
  B -->|done, conflict, refused, not known| O
  O --> R[Read model: reads again]
  R --> F
```

| Kind of state | Owner | Lives | Not in |
|---|---|---|---|
| Server state | TanStack Query, in the `read-model` of a feature | as long as the cache | `useState`, the step store |
| Address: place, panel, step, filters, days and people of a new reservation | TanStack Router | as long as the address | the step store |
| Draft, unfinished operation, note for the next step | step store | as long as the address asks for the step, over a reload and a sign-in | a component |
| Running request and its answer | step store, in memory | the same, without the reload | a component |
| Local view state: a question is open, a month is shown | the component | as long as the component | anywhere above |

The step store stands above the pages. A panel that is built again, because the window became narrow, therefore finds its draft, its running
request and its answer. Today three mechanisms do that work: receivers by name, the hand-over of the arrival, and requests owned by the page. They go.

## Folders

```text
app/                       start, router, who may open an address, navigation
architecture/              the rules as tests
shared/
  api/       http.ts, answer.ts (the only reader of an answer), pages.ts
  step/      the step store, useDraft, useOperation, useNote, the message about an unfinished operation
  panel/     ListWithPanel, PanelBody, ActionBar, FailureList: what a feature uses
    nevo/    the adapter: the only place that knows the panels of Nevo UI
features/reservations/
  read-model/              also state, countdown, version
  list/  details/  calendar/
  reserve/  confirm/  cancel/  change-dates/  withdraw-change/  reserve-again/
features/rooms/
  read-model/  list/  details/  add/  change/  take-out-of-use/
features/hotels/
  read-model/  list/  details/  add/  name/  delete/
```

- An operation has its hook, its texts for each answer, its rules and their tests in its folder. Its request is in the `api.ts` of the feature.
- `details` is the panel: it shows the entity, decides which actions there are, and puts the operations into the bar. It has no knowledge about answers.
- `canChangeDates` belongs to `change-dates`, `panelStateOf` to `details`, `stateOf` and the countdown to the read model.

### Directions

`app` → `list` → `details` → operations → `calendar`, read models → `shared`. The architecture test gets a list for each feature:

| From | May import |
|---|---|
| `list` | `details`, `reserve`, `add` (only the definitions of their panels) |
| `details` | the operations of its feature, `calendar` |
| `change-dates`, `reserve` | `calendar` |
| any operation | no other operation |
| files directly in the feature | only `api.ts`, `messages.ts`, `index.ts` and functions two operations share; they import no operation |

Existing rules between features stay. New rules of the test: only `shared/panel/nevo` names `defineSecondaryStack`, `useSecondaryNavigation`, `useSecondaryStack`,
`useSecondaryLeaveGuard`, `AppWorkspaceProvider`; only `shared/step` uses `sessionStorage`, apart from `shared/session.ts`; only `shared/api/answer.ts` reads `nevoCode`
and the status of an answer. Each rule is shown with a wrong example (AC11, AC12).

## Operations

### One reader of an answer

`shared/api/answer.ts` turns what the HTTP client gives into one of these. It replaces four functions that do the same today.

```ts
export type Answer =
  | { kind: 'done'; version: string | null } // null after a deletion
  | { kind: 'conflict' }                    // concurrency-conflict
  | { kind: 'refused'; code: string }       // 409 with any other code of a business rule
  | { kind: 'gone' } | { kind: 'forbidden' }// 404, 403
  | { kind: 'too-old' }                     // operation.expired
  | { kind: 'unknown' };                    // no answer, a server error, try again later, anything not known here
```

`operation.reused` and a bad request are errors of our own code. They count as `unknown` for the user and are written to the console. An ended sign-in (401) is
no answer: it starts the sign-in, and the operation stays unfinished.

### One running operation

`useOperation` in `shared/step` is what `useHotelChange`, `useRoomChange` and `useReservationActions` have in common, and nothing more.

```ts
const cancel = useOperation('reservation.cancel', cancelReservation);

cancel.running;                                  // one operation of a step at a time
cancel.unfinished;                               // sent, and the result is not known
await cancel.run({ hotelId, reservationId, version });    // Settled | undefined when one is running
await cancel.tryAgain();                         // exactly the same once more
cancel.dismiss();
```

| It does | It does not |
|---|---|
| makes the identity, keeps the operation in the tab **before** it is sent | know a text, a code of a business rule, or an address |
| sends unchanged contents of an unfinished operation with its old identity, other contents with a new one | read anything again |
| forgets the operation after every answer except `unknown` | decide what an answer means |
| tells whether the step was left meanwhile, and gives a failure then to the list | send anything by itself |

The rules for the identity (N2) in one place:

| Situation | Identity |
|---|---|
| Nothing unfinished | new |
| Unfinished, the user presses "Try again", or the button with the same contents | the old one, with the **old version**, also when a newer one is on the screen |
| Unfinished, the user presses with other contents | new; the unfinished one is forgotten |
| After `done`, `conflict`, `refused`, `gone`, `forbidden` | new |
| Older than 24 hours | "Try again" is not offered; the message says that the result can no longer be found out |

Repeating the old version is right: when the first request was done, it is a replay; when it was not and somebody changed the entity, it is a conflict, and
the next press is a new operation on what the user sees.

An identity is a UUID version 7, made from `crypto.getRandomValues` and the time. A wrong clock on the device would make every identity look too old or not yet valid, so the
time is corrected by the difference to `iat` of the access token when it arrived.

### An operation from the press to the result

Each operation is a hook of about 40 lines that reads from top to bottom:

```ts
/** Confirms the reservation, or its new dates. */
export function useConfirm(reservation: Reservation) {
  const operation = useOperation('reservation.confirm', confirmReservation);
  const read = useReadReservationAgain(reservation);
  const { say, notice } = useConfirmMessages(reservation);

  const settle = async (settled: Settled | undefined) => {
    if (!settled) return;                                  // another press is on its way
    const present = await read();                          // also after a failure: it may have been done
    say(settled.answer, present);
  };

  return {
    ...operation,
    notice,
    confirm: () => operation.run(contentsOf(reservation)).then(settle),
    tryAgain: () => operation.tryAgain().then(settle),
  };
}
```

What every operation does with an answer is [B4](behaviour.md#b4-what-the-ui-does-with-an-answer). Two more rules:

- **Done, changed since (N4):** only after "Try again", which the step knows by itself, and only by comparing the version of the answer with the one that was read. No other comparison of contents exists any more:
  `contentOf`, `matchesUnanswered`, `matchesOwnProposal` and `hasName` go.
- **Done, but not read:** stays as today. "Try again" there only reads.

No operation reads before it sends. The version makes that unnecessary, and one press is one request (AC7).

### The message about an unfinished operation

`UnfinishedOperation` stands at the top of the panel when a result is not known and the message above the button is not there: after a reload, after signing in, or when the
present state no longer offers the button. It is an `Alert` of Nevo UI in the tone `attention` with "Try again" and a way to close it. It is also shown when the entity is gone, for example after a
deletion. Within one visit the present message above the button stays as it is.

## The step store

`shared/step/steps.ts` is a small store without React, tested as functions. A step is named by the panel and the step, for example `reservation:<id>/dates`.

| Entry | Written by | In the tab |
|---|---|---|
| draft | the form | yes |
| unfinished operation: identity, name, contents, time | `useOperation` | yes |
| note for the step that opens next, for example "just held" | the operation before it navigates | yes, without data of the backend |
| running request, last answer | `useOperation` | no |

- **Leaving:** the panel adapter tells the store when the address no longer asks for a step. Then its entry is removed. Going to the sign-in and reloading do not change the address of the
  router, so they remove nothing. A failure that comes later goes to the list, as today.
- **Whose:** the key in `sessionStorage` contains the application address, the identity host, the client and the `sub` of the token. At the start everything of another owner and everything older than 24
  hours is removed, before the first page is drawn. Signing out removes all.
- **Reading back:** each form gives a function that reads its draft from `unknown`. What it does not recognise is removed. There is no schema library.
- A tab that cannot keep anything is a store in memory only.
- When the backend answers 403 for the entity, the unfinished operation of its step is removed. The draft stays, because it has only what the user entered (N8).

### Drafts

A draft has only what the user entered, and the version they saw when they began. What is shown is computed from draft and present state by a pure function of the operation:

```ts
export interface RoomDraft { name?: string; capacity?: number; version: string }

/** What the form shows and what "Save changes" would send. */
export function roomEditOf(draft: RoomDraft | undefined, present: Room | undefined): RoomEdit;
// { name, capacity, unchanged, differs: { name?: string; capacity?: number }, send?: { name, capacity, version } }
```

| Case | `differs` | `send.version` |
|---|---|---|
| Draft begun on the present version | empty | the present one |
| The present version is another one | the present values that are not what is typed | the present one, because the user now sees it. The first time this happens without a refusal the form shows the message for a conflict too |
| The present state is not read yet, or the right is not known | empty | nothing: the form cannot be sent |
| The room is out of use, or gone | the present values, when they may be read | nothing, with the reason |

After a conflict the list is read again, so the second row applies and the next press sends the version on the screen. The question before "Take out of use" and "Delete" belongs to the version it was asked for:
when the version changes, it closes.

| Form | Draft |
|---|---|
| Add a room, add a hotel | the values and the id of the new entity |
| Change a room, name a hotel | touched fields, version |
| Change dates | the chosen days, version |
| New reservation | none; its values are in the address |

"Add room" answered with `room.already-registered`: the operation writes the typed values as a draft of the added room and opens its panel. The next rule is the second row of the table, with the
stored values next to the typed ones (S6). Hotels do the same, which replaces `draftName` in the navigation state.

## Change dates

The step stays open until the user leaves it (N6). One pure function says what it can do now; the component shows it.

```ts
export type DatesStep =
  | { kind: 'choose' }
  | { kind: 'ready'; again: boolean }     // `again`: changed since the days were chosen, to be confirmed anew
  | { kind: 'taken' } | { kind: 'checking' } | { kind: 'unchecked' }
  | { kind: 'not-now'; why: 'proposal' }
  | { kind: 'never'; why: 'cancelled' | 'over' | 'ran-out' };
```

It is computed from the reservation, the clock, the free nights and the draft. `eligible`, the effect that closes the step, the snapshot of the reservation and the comparison of
contents go. Opened directly by its address when new dates are not possible, the step shows the reason in the same way. Today it leads back to the reservation; **V3 covers this**, because
the step no longer closes by itself.

## Addresses

- Every route has `validateSearch`, with a function of the feature that owns the parameters. The router in `app` only puts them together.
- A wrong value becomes `undefined`, with the key present. This was tried with the installed router: the address keeps what was typed, and the typed parameters do not have it. Leaving
  the key out would let the wrong value through the parameters of the parent route.
- Components read `useSearch` and `useParams`, never `location.search`.
- A feature opens an address with the typed `navigate` or `Link`. Helpers such as `openReservation` exist where more than one place opens the same.
- `HistoryState` is declared once. It has one entry, `fromPanel`, which says that "Change dates" goes back in the history. Everything else that is in it today becomes a note or a draft of the next step.
- `redirectFor` uses the matched route instead of regular expressions.

All casts of parameters and state disappear with this. The four casts of text keys get a type for keys with parameters (AC8).

## Panel adapter

`shared/panel/nevo` contains `usePanelByAddress`, `PanelStep`, `definePanel`, the focus after a move and the width. Its border to the rest:

| In | Out |
|---|---|
| `PanelTarget \| null`: which panel and step the address asks for | navigation to the address the arrow or the cross leads to |
| `definePanel({ id, steps })` | `stepLeft(step)` for the step store |

- **One owner above the pages.** Today each list page opens and closes the panel. When the place changes, the old page closes what the new one has just opened. One owner in the layout knows only the present
  address, so this cannot happen.
- **Opening a stay from a room (Q5):** without the reload it works in the tests at 1440, 1024 and 375 px with the installed Nevo UI. Whether the animation on a real phone does too is checked in the running
  application by the Task that builds the adapter. If it does not, the reload stays, isolated in the adapter, and is in the [proposal](nevo-ui-proposal.md).
- With the proposed version of Nevo UI the folder is deleted, `ListWithPanel` passes its target on, and no feature changes (AC12).

## Errors, rights and reading again

- **403 in one place:** `createQueries` removes the data of a query that is answered with 403. This was tried with the installed TanStack Query: the data goes from the cache and the screen, the error stays, and nothing is read in a loop. The checks in the single hooks
  go, and a read model cannot forget it (V4, E1).
- `useAfterChange` in each read model says what a change makes old: the entity, the lists, the free rooms, the rooms. Operations call it and know no query key.
- A changed entity is put into the cached lists before they are read again, as today, so that the former state does not flash.
- Rights stay as they are: `undefined` is not known, and an action waits for it.

## Which rules stay in the browser

| Rule | Where | Why |
|---|---|---|
| Which actions a panel offers, the countdown | browser | Presentation. It changes every second, and the backend refuses with a code what is not possible |
| Whether new dates can be chosen (N6) | browser | A rule of the screen. The backend allows more |
| First possible day, free rooms, blocked nights | browser, from data of Availability | Help while choosing; the hold decides |
| Empty or too long name, capacity | both | The message at the field, before anything is sent |
| When "Reserve again" is possible | **moves to the backend** | A business rule that only the browser knew |
| Whether an own command was done | **moves to the backend** | The browser guessed |

The backend gets no list of allowed actions in its answers: it would be out of date as soon as a hold ends.

## Lint

- One `eslint.config.js` in each front end: `typescript-eslint` recommended, and **all** rules of the preset `recommended-latest` of `eslint-plugin-react-hooks` as errors. No format rules.
- Two rules of our own through `no-restricted-syntax`: `as never` and `as unknown as` (AC8).
- `npm run lint`, and one step for each front end in the existing job `web`.
- Lint comes first and is strict from the start. What Booking violates on that day is in `eslint-suppressions.json`, the file ESLint makes for this. Each Task removes the entries of what it touches; the last one deletes the file.
  A new violation fails at once.
- The IAM console starts without an entry.

## What goes

| Today | Instead |
|---|---|
| `useReservationActions`, `performAction`, `writeOutcome`, `actionFailure` | the operations `confirm`, `cancel`, `withdraw-change`, `reserve-again` |
| `useHotelChange`, `useRoomChange`, `useStepAnswer`, `receivers`, `presses` in `failures` | `useOperation` and the step store |
| `useHoldNewDates`, `proposeDates` | `change-dates` with its pure function |
| `useReservationRequest` and its context, `arrivalHandoff`, `useArrivalAfterHold` | `reserve`, and a note for the next step |
| `hotelRefusal`, `roomRefusal`, `holdRefusal`, `refusal` | `answer.ts`, and a table of codes in each operation |
| `OldKeptAlert`, `reservation.oldKept` | nothing, when AC6a is met (V2) |

`presses.ts` for the double click, `ActionBar`, `FailureList` and `useNotify` stay.

## Accepted behaviour and how it is kept

| Behaviour | Kept by |
|---|---|
| A late answer does not move the user | `run` says whether the step was left; navigation asks it |
| Failure after leaving stands above the list | the step store hands it to `FailureList` |
| Double click is one operation | `running` in the store, set before the first render |
| Layout changes during a request | the store is above both layouts |
| Focus after an action, after arriving, after closing | unchanged in the adapter and `ActionBar`; the note "just held" moves it to the state |
| "Change dates" goes back in the history | `fromPanel` |
| A panel of another hotel changes the chosen hotel | unchanged |

After a reload the panel of a reservation that was just held, and that cannot be read, says that it is held, but no longer the name of the room. The name comes from the backend, so it is not kept in the tab (N9).

## Tests

- Pure functions first: `answer`, `steps`, identity, `roomEditOf`, `DatesStep`, `panelStateOf`, the readers of parameters.
- Each operation has one test file that drives the whole application, as today, with the matrix done, conflict, refused, not known, replay with and without a change since, left meanwhile, reloaded.
- `test-support` answers with versions and records each identity, so that a test can count operations and not only requests.
- A test that checked a removed mechanism, such as reading before sending, is replaced and listed with the requirement (AC15).
