# Return command results and map HTTP outcomes consistently

Row 2, F4/F7/F8, A7/9/10, D-19. In NEvo.Messaging.Cqrs and Messaging.Web implement the draft result command, handler, dispatcher overload and route with existing registration. Update implementers including test doubles. Expose ToHttpResult and remove the NEvo.Iam.Web friend access used for this conversion. Use the public method in existing Messaging.Web consumers. Keep NEvo.Iam.Identity on its existing HTTP conversion. Preserve operation-specific mappings until their callers migrate. Bind parameterless queries without inherited fields. Map all Booking my-rights endpoints through the query pipeline, keeping rights in each module.

Fail first for T37/38. Test every F4 registration and dispatch rule, Unit and typed results, cancellation, unchanged parameter binding, 400/403/404/409/500 and successful JSON including 200 {}. Verify authenticated and refused rights requests in both deployments. After the parameterless query regression passes, remove the solved `MapQueryEndpoint` entry from docs/project/known-issues.md. Update the commands guide, affected package pages and F4 implementer/decorator upgrade with breaking title and footer.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Keep existing package directions and opt-in behaviour. Add no package or reference. For each F change include package tests, compatibility notes and a before/after consumer comparison for AC39.

Run nevo-specflow docs check and refresh indexes with --write if needed.
