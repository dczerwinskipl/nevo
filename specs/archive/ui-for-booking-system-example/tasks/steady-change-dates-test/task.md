# Find why a chosen departure is sometimes lost

In a clean checkout the first full `npm test` failed at `app/changeDates.test.ts:210`: after 13 and 16 January were picked, the panel still asked for the day of departure. The same test passed alone. The CI runs these tests, so
it can fail there without a reason. It can also be a real defect: a second press that is lost for a user too.

What is known: the test waits up to 3 seconds for "the room is free", and in that time the panel still asked for the departure. So this was not only a slow answer. The second press was lost, or it was taken as a new arrival.
The cause is not known.

## Scope

- **Reproduce it first:** the full suite several times, and the file alone while the computer is busy. Write down how often it failed.
- **Find the cause.** Places to look at, none of them proven:
  - `features/reservations/calendar/useArrivalChoice.ts`: the waiting arrival is kept by an effect, so a press that comes before it finds the former one
  - `StayCalendar.tsx`: `onChange` drops a period with a blocked night without a word, and the blocked nights can arrive between the two presses
  - `pickDays` in the test: it waits a fixed 150 ms between the two presses, and the first test of a file also pays for loading the application
- **Correct it where it is:**
  - when a user can lose a press too, in the calendar, with a test that fails before the change
  - when only the test is wrong, in the test: wait for what it needs before the second press, for example "Now choose the day of departure.", in place of a fixed time. The same for the other uses of `pickDays`, and for helpers
    in `app/*.test.ts` that press two days in the same way

**What must be right**

- No longer waiting time, no repeated run of a failed test and no skipped test as the correction.
- What the calendar does for the user stays as it is in `ux.md`: a first press for the arrival, a second for the departure, and a press on or before the arrival chooses the arrival again.
- When it cannot be reproduced, say so with the number of runs, make the waiting explicit all the same, and do not call the cause found.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm run build`, and `npm test` ten times in a row without a failure; `npm test -- app/changeDates.test.ts` ten times while the computer is busy. The numbers before and
  after the change
- When the calendar changed: choosing days by mouse and keyboard in a browser, quickly one after the other, in "Change dates", in a new reservation and in the filter of the list
