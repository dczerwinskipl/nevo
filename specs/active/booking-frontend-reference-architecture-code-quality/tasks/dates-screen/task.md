# Review chosen dates after a reservation changes

R18, AC4/16. Prepare the dates mockup (task document dates-screen-mockup.md) for Booking web. S5, N6, K8/K11 and V3. Show retained days, current reservation, recheck, explicit confirmation and readable disabled state including direct entry. Capture current screens before changes. Use made-up data for unavailable answers and existing reads where available. Show exact English and Polish wording per Texts to the owner before building the changed states.

## Acceptance

Record owner acceptance of the mockup and working flow, including keyboard focus, both themes and widths 1440, 1024, 375 and 320. Keep fixtures isolated from production. Leave new API wiring to dependent Tasks.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
