# Nevo UI proposals from the booking example

Paths below start in `examples/BookingSystem/web`. Each proposal describes a change the library could offer to other applications. Hotel rules and translated labels stay with the application.

## Choosing nights

In `features/reservations/calendar/StayCalendar.tsx`, reception needs to see the stay while choosing a room. The field in `DateRangePicker` opens a month and requires a separate confirmation. Export a standalone range calendar with a configurable number of continuous weeks (five here), including weeks across a month boundary. Report arrival while departure is pending and commit on the second choice.

Expose blocked **nights** and their key (`TakenHatching.tsx`, `StayKey.tsx`). A guest can depart on the day another arrives. Let the caller highlight a second period with a distinct key so the guest can compare the current stay with proposed dates.

## Panels and navigation

| Where | Problem | Proposed library change |
|---|---|---|
| `shared/panel/ActionBar.tsx`, `useActionBar.ts`, `presses.ts` | Sticky actions work beside a list. A full-screen phone panel clips them, so the example fixes the bar and measures its height. A double click can activate a replacement action. | Give the panel a persistent footer that reserves its own space. Let a confirmation question replace the actions with the safe choice at the lower edge. Protect newly displayed controls from a repeated press at the same spot or with the same key (700 ms here). |
| `shared/page/FloatingViewName.tsx` | Once the tabs scroll away on a phone, the user loses the current view. A portal positions a selector between the shell buttons by hand. | Offer a main-page slot like the panel's `renderCompactNavigation` between the floating buttons. Let the page supply its view selector when the tabs disappear. |
| `shared/panel/PanelStep.tsx` | The router knows the address but cannot read the active step from outside the panel. Two steps can be mounted during a transition. A leave guard infers Back and Close. | Expose the active step and depth through `useSecondaryNavigation`, with updates for Back and Close. |
| `shared/page/useNavigationInDrawer.ts` | The page repeats the 1108 px breakpoint. A shell change can silently put page controls in the wrong layout. | Expose whether `AppShell` uses drawer navigation separately from whether the drawer is open. |
| `app/useNavigationFocus.ts` | On a wide screen or with the drawer closed, navigation can leave keyboard focus on the old link or the document body. | Let `useAppNavigationFocus` focus the new page heading after rendering even when no drawer closes. Leave same-page panel focus to the panel. |

## Number fields with steppers

- In `features/reservations/reserve/ChooseRoom.tsx`, the input's intrinsic width pushes the plus button outside a 128 px field. The example forces a shrinking grid column. Let the input inside `NumberInput` shrink to fit between the buttons, for example with zero base width and flexible growth.
- In `features/rooms/edit/RoomFields.tsx`, right alignment puts the capacity against the plus button. The form overrides the nested input's alignment. Centre the value when `showSteppers` is set and keep right alignment for plain numbers.
