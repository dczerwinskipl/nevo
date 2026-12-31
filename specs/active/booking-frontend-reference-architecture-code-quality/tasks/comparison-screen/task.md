# Review edits beside current room and hotel values

R18, AC4/16. Screens first. There is no specification mockup. Use the approved architecture for new code and the current Booking guide for baseline behaviour. S1/S6, K1/K2/K5, V1/V6. Show differing fields, add-room recovery with explicit Save changes, renewed destructive confirmation and deleted or inactive targets. Capture current screens before changes. Run the screens in Booking with real components and made-up data. Show the owner wide and phone pictures of the important states with exact English and Polish wording from the meanings in Behaviour, Texts.

## Acceptance

In step 1 register the Task document ux.md (type ux) with headings “Screens to accept” and “Differences from the mockup”. Include both languages, states, focus, both themes and widths 1440, 1024, 375 and 320. State that there was no initial mockup and describe differences from any preview. Record the owner’s accepted version and wording at approval. Screenshots may accompany the document.

In step 2 finish the accepted components with existing reads where available. Keep fixtures out of production. The dependent work in management-ui connects missing API data and tests real refusals.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
