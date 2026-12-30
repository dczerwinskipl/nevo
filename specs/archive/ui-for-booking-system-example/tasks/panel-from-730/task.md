# Keep the actions in the panel from 730 px

In a window from 730 to 839 px a panel stands beside the list, but its bar of actions has the form of a phone: it lies over the whole width of the window and covers the lower part of the list. "Cancel reservation" then looks
like an action of the list. `ux.md`, "Narrow window": below 730 px it is a phone, from 730 px the panel stands beside the list.

**Cause,** from the types of the packed Nevo UI (`app/workspace/useWorkspaceLayout.d.ts`): a panel stands beside the list from 730 px, while `supportsSplit` of `useWorkspaceCapabilities()` changes only at 840 px. For content
in a workspace Nevo UI has `useWorkspaceLayout()`, whose `mode` is the layout that is really on the screen. The booking UI asks `supportsSplit` everywhere.

## Scope

In `examples/BookingSystem/web`, every place that asks `supportsSplit`:

- in a panel: `shared/panel/ActionBar.tsx`, `PanelBody.tsx`, `PanelHeading.tsx` (hotel under the title), `calendar/StayCalendar.tsx`, `calendar/StayView.tsx` (height of the days)
- in a list: `shared/panel/PanelRow.tsx` and `list/ReservationRow.tsx` (arrow at the end), `list/ListFilters.tsx` (sheet or line), `shared/page/ViewTabs.tsx` (short names, floating name)

A panel follows the layout that is on the screen. **For the list, check first** what `mode` says between 730 and 839 px while no panel is open: opening a panel must not change the list from its phone form to the other one. When
`mode` does not fit there, the list needs one rule of its own for 730 px, in one place in `shared`.

`development.booking-frontend`: which of the two a component asks, and why.

**What must be right**

- From 730 px nothing has its phone form, below 730 px everything has it, whether a panel is open or not.
- When the width of the window changes with an open panel, what was typed, a question that is open, an action under way and its message stay as today.
- At 840 px and wider, and below 730 px, nothing looks different from before.

**Not in this Task:** the IAM console, which asks `supportsSplit` too. When it has the same gap, record a note.

## Tests

- The bar in the panel and the list in its wide form at 780 px, with and without a panel; the phone form at 700 px (`wideWindow(width)` of `test-support/application.ts`).
- `ActionBar.test.ts` and `StayCalendar.test.ts` replace `useWorkspaceCapabilities`; they follow the change.

## Verification

- `npm run typecheck`, `npm test`, `npm run build`
- In a browser at 700, 729, 730, 780, 839, 840, 900 and 1024 px: the panel of a reservation with an open question, "Change dates", a new reservation, a room and a hotel; the lists with and without a panel. The bar begins
  where the panel begins, measured and not only looked at
- Making the window narrower and wider over 730 and 840 px with an open panel
- The check of `development.ui-design` at 780 px in English and Polish and in both themes (AC14)
- `nevo-specflow docs check`
