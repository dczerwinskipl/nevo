# Complete the Booking code audit and verify both deployments

R1–9/16–23, AC7–22/24–27. Close inventory gaps across all Booking web files. Remove remaining obsolete mechanisms per What goes, enforce all import lists, justify assertions and exceptions, delete suppressions. Record React review answers per operation, replacement coverage and changed expectations with requirement IDs. Confirm no deployment branches or business command sequences. Review existing Nevo UI proposal against AC13 with owner, without changing Nevo UI.

## Acceptance

Run root dotnet build then dotnet test. Run demo/demo-data.mjs and walkthrough against both deployments. Record every AC20/22 scenario manually including auth transitions, proxy and deep links. Compare same dist except runtime config and before/after screens at 1440/1024/375/320 in EN/PL, both themes and keyboard. Classify every difference by V1–9 and agreed K rules. Use shortened TimeToConfirm and restore. Verify negative imports and lint in both apps.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
In web/iam run npm run typecheck, npm test, npm run lint and npm run build. For shared/login changes run npm run build:login and include output. Then run dotnet test tests/NEvo.Iam.AdminUi.Tests at root.

Row 13. Run the final Booking SQL Server category in both deployments (dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer). Recheck all example walkthroughs independently. Produce AC37 and AC48 evidence for the final guides, including each confirmed A/S finding and exact old and new test names per guarantee. Reconcile all trial failures including A25, migrations and audit with actual passing evidence. Check each remaining throw and IServiceProvider use with its justification, find one operation per module and trace authorization, transaction and outcome end to end. Ensure all new type and reference checks reject bad examples and pass cleanly. Fix any remaining in-scope example defects with tests first. Run nevo-specflow docs check for documentation changes.

## Verification and handoff

This replaces web-audit with revised dependencies. Preserve its accepted inputs and address the transferred notes. Verify hotelId on every write and equal first and repeat responses without replayed. Test changed-since messaging from returned version and fresh state, never from a guessed result.

Recheck the complete backend Verification table. Drive every endpoint with a changed answer through both a refusal and an unexpected failure. Include all host route, hybrid, gateway and dispatch checks. For any .NET repairs run dotnet build then dotnet test again, and repeat affected SQL and frontend checks.
