# Keep a panel that was left from disturbing what is open now

Two defects have the same reason: a panel that the user has left still does something in the page that is open.

1. **The application crashes on a phone.** A jump from the summary of a new reservation straight to another place shows "Something went wrong" in place of the whole application. Failures that stood above the list are lost, and
   so is the answer of a "Reserve room" that is on its way. Seen as `maria` at 375 px: Rooms, Reservations, new reservation, a room, then `history.go(-3)`, which is what holding down "Back" does.
2. **A late reading takes a new panel away.** Found by reading the code, not seen in a browser. "Add room" was done, its reading failed, "Try again" reads slowly. The user leaves and opens "Add room" again. The late reading
   finds the address `/rooms/new` and opens the panel of the first room, and what was typed goes. "Take out of use" closes its panel in the same way.

## Scope

- **The crash.** Probably Nevo UI draws the left panel once more in the page of the next place, for its closing movement. `Summary` then calls `useReserveRoom()`, whose context is only around `ReservationsPage`, and it throws.
  Prove this first. Afterwards the summary that is being left draws what it had, or nothing, and offers no action.
- **All panels** in the same situation: new reservation, reservation, "Change dates", room, hotel. None may need something that only its own page has. When one does, it is corrected in the same way.
- **The late reading** in `rooms/edit/useAddRoom.ts` and `useDeactivateRoom.ts` (`readOnly`): it changes the address only when the panel was not left since "Try again" was pressed. Use the rule there is in
  `shared/panel/useStepAnswer.ts`: the address decides, also when the same address is open again. Whether the component is still there does not decide, because a change of the layout builds it again.
  `hotels/edit/useAddHotel.ts` asks its component; bring it to the same rule, so that there is one.

**What must be right**

- "Reserve room" that is on its way when the user jumps: the short message when it was done, the message above the list when it failed, as `ux.md` says for a panel that was left.
- A late reading still brings the list up to date; it only opens and closes nothing.
- Without leaving, everything is as today: after "Try again" the panel of the new room opens, and the panel of a room out of use closes. Also when the layout changed between the two.
- The error page for real errors stays. The crash is not hidden by catching it.

## Tests

- In the layout of a phone: from the summary to Rooms and to Hotels in one step, with and without a request on its way, and with a failure that was told before.
- "Try again" after "Add room", "Take out of use" and "Add hotel": left and opened again before the answer, left and not opened again, not left, layout changed meanwhile.
- Each test for a defect fails before its correction.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In the running Compose setup at 375 and 1440 px: the steps of the crash, from the summary and from every other panel, to both other places; also with the address changed to `/reservations` and then to `/rooms` or `/hotels`
- In a browser with the reading held back: the steps of the late reading, with something typed in the second "Add room"
