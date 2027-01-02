# Move client credentials and the current profile into NEvo

Row 11, F9/F10, A11/14/16/26. Reproduce the first-call hang with a bounded test. Implement NEvo.Web AddClientCredentials, cache and refresh, named token client and timeout. Preserve manual strategies. Replace Booking’s nested strategy. Map GET `{prefix}/me` in NEvo.Iam.Identity with unchanged JSON and no extra permission. Keep the query result as `Either` through the existing `IamIdentityManagementEndpoints.Result` conversion at the HTTP boundary. Keep NEvo.Iam.Identity.csproj references unchanged. Remove duplicate OwnProfile mappings and linked source. Remove the COPY of examples/BookingSystem/NEvo.Booking.Identity.Api from examples/IamConsole/Dockerfile. From the repository root verify the independent host image with `docker build --file examples/IamConsole/Dockerfile --target iam .`. Give IamConsole.Host its own minimal setup and mail sender. Use injected setup classes with ExecuteAsync<TService,T> in both hosts (A13).

Test concurrent first sends, expiry, failure, empty identity databases, T37, no user, application 404, refusal 403 and unexpected 500. Check one endpoint at both console prefixes, actual console against a host with no custom profile and existing Booking route maps. Update package pages, setup docs, READMEs and known issues. Include F10 breaking title and footer explaining removal of custom me.

In web/iam run npm run typecheck, npm test, npm run lint and npm run build. From root run dotnet build examples/IamConsole/NEvo.IamConsole.Host and dotnet test tests/NEvo.Iam.AdminUi.Tests. Run the IAM SQL suites with dotnet test tests/NEvo.Iam.Identity.Tests --filter Category=SqlServer and dotnet test tests/NEvo.Iam.Tests --filter Category=SqlServer.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Keep existing package directions and opt-in behaviour. Add no package or reference. For each F change include package tests, compatibility notes and a before/after consumer comparison for AC39.

Run nevo-specflow docs check and refresh indexes with --write if needed.
