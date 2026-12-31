# Connect room and hotel drafts to versioned operations

AC4/5/7/14–16/23/30/33/34. In Booking web features/rooms and hotels migrate each read model, list, details and six operation folders. Replace shared change hooks with step operations. Connect approved comparisons with real results and refusals, remove fixtures. Cover S6, K1–5, missing hotel name, inactive room and renewed destructive confirmation. Show current values beside unsaved edits. Only explicit versioned Save changes writes after an existing create.

## Acceptance

Use one application test file per operation and count requests and identities for every create/retry row. Test done, conflict, definitive and temporary refusal, unknown, replay with/without intervening change, leave, resize and reload. For every form verify N9 restoration and erasure, expired sign-in, misleading present state, lost rights and no automatic write. Check focus and both languages against approved screens. Test roomEditOf and name rules. Before repairing E2, replace the management-pipeline characterization with a regression that fails on the previous behaviour. Cite V6 and R21 in the AC15 ledger. Demonstrate E2 restarts sign-in and no hidden second write occurs.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.

Use the accepted wording and states in the predecessor ux.md documents named in context. Verify the integrated screens against those records.

## Verification and handoff

This replaces management-ui with revised dependencies. Preserve its accepted inputs and address the transferred notes. Verify hotelId on every write and equal first and repeat responses without replayed. Test changed-since messaging from returned version and fresh state, never from a guessed result.
