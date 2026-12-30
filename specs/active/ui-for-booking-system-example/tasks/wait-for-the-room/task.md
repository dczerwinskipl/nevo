# Wait for the room before a test presses it

`npm test` of the booking UI fails now and then without a defect: 2 of 6 full runs. CI runs the same command, so a good change can be refused. The test is `keeps a failure that was told before` in `app/leftPanels.test.ts`, once for
`/rooms` and once for `/hotels`. It presses the room `A 102` after a fixed 150 ms (`settle`). When the made-up free rooms come later, the button is not there yet: "Unable to find ... /^A 102/".

## Scope

Only `app/leftPanels.test.ts` in `examples/BookingSystem/web`:

- The test waits until the room can be pressed, and until "Reserve room" is there after the press, as `newReservation.test.ts` does with `vi.waitFor`.
- The other presses of this file that follow a fixed time ("Add reservation", "Reserve room") wait for their button in the same way.

No longer fixed time, no repeated run of failed tests, no skipped test, no removed check. No change of the application, of `test-support/` or of another test file.

## Verification

In `examples/BookingSystem/web`:

- With the free rooms of this file answered 200 ms later: the test fails for both places before the change and passes for both after it. The delay is not committed
- `npm run typecheck`
- `npm test` once: no failure in `app/leftPanels.test.ts`
