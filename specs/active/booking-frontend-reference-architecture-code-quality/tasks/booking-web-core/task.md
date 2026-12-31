# Centralize typed navigation, panel control and step state

R1–9/13/14/16/22/30, AC8–12/30/33/34. Inventory all Booking web hooks, components and tests before refactoring. Capture baseline screens and characterize malformed URLs, focus, layout, late replies and double clicks. Fail first for E1/E4. In app, shared, architecture and test-support implement typed addresses, layout-owned Nevo adapter, answer reader, 403 purge, identity with clock correction, step store and accepted recovery UI with real responses. Keep existing features working while replacing old consumers. Enforce folder directions for migrated slices and isolate panel timing now.

## Acceptance

Test pure readers, identity, answers, step lifecycle and tab contents against N2–4/N8–9. Verify no credentials or server data persist, no stale rooms in any E1 surface or fetch loop. Reject sample forbidden imports and assertions. Exercise room-to-stay on real desktop and animated phone layouts. Keep reload only inside adapter if needed and report evidence.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.

Use the accepted wording and states in the predecessor ux.md documents named in context. Verify the integrated screens against those records.

## Verification and handoff

This replaces web-core with revised dependencies. Preserve its accepted inputs and address the transferred notes. Verify hotelId on every write and equal first and repeat responses without replayed. Test changed-since messaging from returned version and fresh state, never from a guessed result.
