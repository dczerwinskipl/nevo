# Proposal for Nevo UI: a secondary stack controlled by the application

A proposal for the repository of Nevo UI, made from the installed version `0.0.0-gfc4f4838`. Taking it is not part of this Specification (R16).

## Problem

Nevo UI owns which panel and which step is shown. The application can only give commands: `open`, `close`, `navTo`, `back`. An application whose **address** says what is open has a second
owner of the same state and has to keep both together. Booking does this in `shared/panel`:

| Place | Workaround | Missing in Nevo UI |
|---|---|---|
| `usePanelByAddress.ts`, first effect | Remembers what was asked for, because `open` may finish after the address has moved on | a declared state instead of a command |
| `usePanelByAddress.ts`, second effect | Closes the panel when its list page goes, which can close the panel of the next page | the same |
| `usePanelByAddress.ts`, `useFollowingAddress` | `setTimeout`, to learn after a move whether it was the arrow or the cross | an event that says what the user asked for |
| `PanelStep.tsx` | Uses the guard against leaving, which always says yes, as an event | the same |
| `PanelStep.tsx` | An effect in every step that compares it with the address and calls `navTo` or `back` | a declared stack |
| `useStepAnswer.ts` | Gives an answer to a panel that was built anew, because another layout mounts the content again | content that stays mounted when the layout changes |
| `useFocusAfterMove.ts` | Waits 100 ms, looks whether something has the focus, and else finds a heading by data attributes | a target for the focus when no button opened the panel |
| `useArrivalAfterHold.ts` | Waits 300 ms before it moves the focus into a new step | the same |
| `usePanelWidth.ts` | Has the width of the navigation, 268 px, as a constant, to get a panel of 400 px | a width in px, not only a share |
| `CurrentStays.tsx` | Loads the document again to open a panel of another place | one transition from one stack to another |
| `definePanel.tsx` | Every page has the same parameters, typed `Record<string, object>`, and `useData` that is always ready | screens that are plain components |

## Proposed API

A controlled mode of `AppWorkspace`, next to the present one.

```tsx
export interface SecondaryEntry {
  /** Tells entries apart. The same key keeps its content mounted. */
  key: string;
  title: string;
  header?: ReactNode;
  content: ReactNode;
}

export type SecondaryLeave =
  | { kind: 'back'; to: string }   // key of the entry the user wants to go back to
  | { kind: 'close' };

export interface ControlledSecondary {
  /** What is shown, the root first and the shown one last. Empty: only the primary region. */
  stack: readonly SecondaryEntry[];
  /** The user pressed the arrow, the cross, a level of the trail or Escape. Nothing moves until `stack` changes. */
  onLeave: (leave: SecondaryLeave) => void;
  /** Takes the focus when no button opened the entry, or its button is gone. Default: the heading. */
  focusOnShow?: 'heading' | ((entry: string) => HTMLElement | null);
  /** Takes the focus in the primary region after closing. Default: what had it before, else its heading. */
  focusOnClose?: () => HTMLElement | null;
}

<AppWorkspace secondary={controlled} secondaryWidth={{ preferred: 400, max: 0.5 }} …>
```

```tsx
// all that Booking would write
<AppWorkspace
  secondary={{
    stack: entriesOf(address),
    onLeave: (leave) => navigate(leave.kind === 'close' ? list : addressOf(leave.to)),
    focusOnClose: () => rowOf(lastId),
  }}
/>
```

## Behaviour

| Change of `stack` | Transition |
|---|---|
| one entry more, the former ones equal | push |
| fewer entries, a beginning of the former ones | pop, also over several levels in one step |
| another root | replace, without closing in between |
| last entry with another key, the same length | replace of the last one |
| empty | close |
| a new array with the same keys | none; the content is only drawn again |

- **The last one wins.** A `stack` that changes during a transition ends it at the newest one. No earlier one shows up again.
- **Nothing moves by itself.** When the application does not follow `onLeave`, the panel stays. A guard against leaving is then a decision of the application, and `useSecondaryLeaveGuard` is not needed in this mode.
- **Wide window:** the shown entry stands beside the primary region. The arrow is there from the second entry on, the cross always.
- **Narrow window:** the shown entry covers the primary region. The arrow is there from the first entry on; there it is `close`.
- **A change between the two** keeps the content of each entry mounted: state, running requests, scroll position and focus stay.
- **The entry that is left** stays drawn and `inert` until its transition ends, with its last content. It is not updated any more.
- **Browser history** belongs to the application. `browserHistory` of the provider has no effect in this mode.
- **Reduced motion** ends every transition at once, with the same focus.

## Compatibility

- Without `secondary` nothing changes. `defineSecondaryStack`, `useSecondaryNavigation`, `useSecondaryStack`, tabs and the pinned tab stay as they are.
- Both modes in one workspace are an error of the developer, reported in development. `open` in a controlled workspace resolves `false`.
- `secondaryWidth` is new and optional; `secondaryRatio` keeps its meaning and wins when both are set. `onSecondaryRatioChange` works in both modes.
- Tabs in the controlled mode are left out on purpose. `stack` could later become one of several, without a change for who uses it.

## Acceptance criteria

1. An application shows, changes and closes a panel with props only, without an effect and without a promise.
2. The arrow, the cross, a level of the trail and Escape each call `onLeave` once, with what was meant, before anything moves.
3. When `stack` stays unchanged after `onLeave`, the same entry is still shown and has the focus.
4. Each row of the table of transitions is tested wide, narrow, and with a change of the width in the middle of the transition.
5. Going from one stack to another in one change shows the second one, also narrow, when primary regions are replaced at the same time.
6. A field with a typed text keeps text and focus when the window changes between wide and narrow.
7. After every transition the focus is on one of: the button that opened it, `focusOnShow`, `focusOnClose`, the heading. Never on `body`.
8. A panel wished 400 px wide is 400 px wide at 1440 and at 1024 px, whether the navigation is open or not.
9. All present tests of the uncontrolled mode pass unchanged.

## What Booking could delete

The folder `shared/panel/nevo` with `usePanelByAddress`, `PanelStep`, `definePanel`, `useFocusAfterMove` and `usePanelWidth`, the wait before the focus on a new reservation, and the reload when a stay is opened from a room, if it is
still there. `ListWithPanel` keeps the names of the buttons and passes the address on. No feature changes.
