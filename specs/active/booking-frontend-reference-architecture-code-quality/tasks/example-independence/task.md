# Make EventSourcing and Concepts independent teaching examples

Row 12, A12/16/19/22, S1/7. In EventSourcing map health locally, drop Booking references and derive DocumentNotFoundException from ResourceNotFoundException. Fail first on T39 then verify 404. Explain deliberate anonymous access and protected approval in Routes.cs and walkthrough, retain aggregate conventions and correct docs/usage/event-sourcing.md. Rename tests, extend TestNamingTests to examples and remove the exemption from testing-strategy. Preserve coverage.

In Concepts replace placeholder work and task folds in DirectTransactionalExecution and NestedExecution with meaningful simple examples. Replace the private audit in ConfigurationAudit with NEvo audit. Remove archived references and explain the purpose and limits of each example in its README. Run both walkthroughs and Concepts tests including RefundTests. Add architecture checks for cross-example project and linked-source references, handler registration where applicable and service-provider dependencies across examples, including hosts outside the solution. Use types and references with deliberate negative controls. Also review every example Dockerfile, including COPY sources and build stages, for dependencies on another example. Record the result for each image, including the standalone IAM host. Check the console independently with dotnet build examples/IamConsole/NEvo.IamConsole.Host after npm run build in web/iam.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Run nevo-specflow docs check and refresh indexes with --write if needed.
