# Keep one timed-out test from failing the others

On a very busy computer single tests of `app/changeDates.test.ts` take longer than the limit of 5 seconds. After such a failure many of the following tests can fail too, with an empty panel: up to 33 of 37 in one run. The report
then shows dozens of failures where there was one, and nobody finds the real one. Seen with 16 and 32 artificial busy threads on 16 cores, not in ordinary runs. It is not the lost press of `steady-change-dates-test`.

The cause was not examined. A guess, not proven: Vitest does not stop a test whose time is over. Its remaining steps go on while the next test runs, and use what the tests share: the made-up server (`rows`, `instead`, `asked`),
the address, the document and the queue of `act`.

## Scope

- **Reproduce it:** the file with the same load as in the note, several times. Write down the number of runs, of first failures and of failures that followed. A test that is made to exceed its time on purpose shows the second part
  without any load.
- **Find what the timed-out test leaves behind,** and correct it where all tests of the whole application get it: `test-support/application.ts`, and not only in this file. The other `app/*.test.ts` use the same helpers.
- **The single timeouts:** some tests wait longer on purpose than others (`pause`, several `sees` of 3 seconds), so their waits together can exceed 5 seconds before a wait has failed. A higher limit for such a test is allowed, with
  the reason beside it. It does not count as the correction of the chain.

**What must be right**

- A test that fails, also by its time, does not change the result of another one.
- No repeated run of failed tests, no skipped test, and the tests check as much as before.
- An ordinary run does not become clearly slower: the time of `npm test` before and after.
- When the cause is not found, say so, with what was tried, and do not call a lower number of failures the solution.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, and `npm test` three times
- With a test that exceeds its time on purpose, in `changeDates.test.ts` and in one other `app/*.test.ts`: exactly one failure. It is not committed, unless it becomes a test of the helpers
- With the load of the note, ten runs of the file before and after the change. Start only the load that is needed, and stop it afterwards
