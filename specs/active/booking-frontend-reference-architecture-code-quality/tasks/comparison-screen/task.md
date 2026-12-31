# Review edits beside current room and hotel values

R18, AC4/16. Prepare the comparison mockup (task document comparison-screen-mockup.md) for Booking web. S1/S6, K1/K2/K5, V1/V6. Show differing fields, add-room recovery with explicit Save changes, renewed destructive confirmation and deleted or inactive targets. Capture current screens before changes. Use made-up data for unavailable answers and existing reads where available. Show exact English and Polish wording per Texts to the owner before building the changed states.

## Acceptance

Record owner acceptance of the mockup and working flow, including keyboard focus, both themes and widths 1440, 1024, 375 and 320. Keep fixtures isolated from production. Leave new API wiring to dependent Tasks.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
