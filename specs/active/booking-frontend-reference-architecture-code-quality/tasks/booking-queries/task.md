# Organize Availability by use case and page overdue stays in SQL

Row 12, A18/23, S3/6/7. Move Availability to D-18 use-case files while preserving D-19, maintenance’s explicit permission reason and N10. Remove unused exporter comments and obsolete TODO in ServiceDefaults. Express overdue once in Reservations domain and translate the same expression into a database filter with ordering and paging before materialization. Map comparable times on both providers and test migration of existing values if needed.
 
Characterize cutoff, time zone and page boundaries using a fixed clock. Verify translated limited reads on SQLite and SQL Server and unchanged outcomes on either side of expiry. Exercise maintenance races, registration completeness including a missing handler and independent reservations. Explain each module’s style and audit choices and the intentional explicit permission in Booking README.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Run dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer with SQL Server enabled in both deployments. Use test clocks for expiry.

Run nevo-specflow docs check and refresh indexes with --write if needed.
