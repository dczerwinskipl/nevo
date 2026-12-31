# Complete the Booking code audit and verify both deployments

R1–9/16–23, AC7–22/24–27. Close inventory gaps across all Booking web files. Remove remaining obsolete mechanisms per What goes, enforce all import lists, justify assertions and exceptions, delete suppressions. Record React review answers per operation, replacement coverage and changed expectations with requirement IDs. Confirm no deployment branches or business command sequences. Review existing Nevo UI proposal against AC13 with owner, without changing Nevo UI.

## Acceptance

Run root dotnet build then dotnet test. Run demo/demo-data.mjs and walkthrough against both deployments. Record every AC20/22 scenario manually including auth transitions, proxy and deep links. Compare same dist except runtime config and before/after screens at 1440/1024/375/320 in EN/PL, both themes and keyboard. Classify every difference by V1–9 and agreed K rules. Use shortened TimeToConfirm and restore. Verify negative imports and lint in both apps.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
In web/iam run npm run typecheck, npm test, npm run lint and npm run build. For shared/login changes run npm run build:login and include output. Then run dotnet test tests/NEvo.Iam.AdminUi.Tests at root.
