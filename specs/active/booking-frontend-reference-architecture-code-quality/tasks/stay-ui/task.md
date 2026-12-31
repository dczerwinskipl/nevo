# Connect reservation operations and retained dates to real answers

AC4–9/14–16/23/30/31/33/34. In Booking web features/reservations migrate read-model, list, details, calendar and all six operation folders per architecture. Replace page requests, arrival handoff, action and date orchestration with step operations and notes. Connect approved screens without fixtures. Preserve countdown, arrival, history and focus. Apply N6, K6–13 and S1–5 with latest reads, retained days, explicit reconfirmation and one ReserveAgain. Verify AC6a evidence before any remaining V2 removal.

## Acceptance

Use one application test file per operation and count requests and identities for every create/retry row. Test done, conflict, definitive and temporary refusal, unknown, replay with/without intervening change, leave, resize and reload. For every form verify N9 restoration and erasure, expired sign-in, misleading present state, lost rights and no automatic write. Check focus and both languages against approved screens. Unit-test DatesStep, state, countdown and panel rules. Prove E3/E5/E6 across reload and changed choices and no inferred success.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.

Use the accepted wording and states in the predecessor ux.md documents named in context. Verify the integrated screens against those records.

## Verification and handoff

This replaces reservation-ui with revised dependencies. Preserve its accepted inputs and address the transferred notes. Verify hotelId on every write and equal first and repeat responses without replayed. Test changed-since messaging from returned version and fresh state, never from a guessed result.
