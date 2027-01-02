# Make EventSourcing and Concepts independent teaching examples

Row 12, A12/16/19/22, S1/7, D-18 (decision 1ebd2112), and the refund example review (note c6f2d5eb).

## EventSourcing

In EventSourcing map health locally, drop Booking references and derive `DocumentNotFoundException` from `ResourceNotFoundException`. Fail first on T39 then verify 404. Explain deliberate anonymous access and protected approval in the endpoints file and walkthrough, retain aggregate conventions (aggregate methods taking the command and caller identity as the documented exception to D-18 rule 6) and correct `docs/usage/event-sourcing.md`.

Apply D-18 module layout to EventSourcing: move commands and queries from `Domain/` to `UseCases/` (one file per operation), move integration events to `Contracts/`, and rename `Routes.cs` and `ServiceCollectionExtensions.cs` to follow D-18 (`DocumentsEndpoints.cs`, `DocumentsModule.cs`). Rename tests, extend `TestNamingTests` to examples and remove the exemption from `docs/development/testing-strategy.md`. Preserve coverage.

## Concepts and Refund example

Review the refund example in full (`Refunds/`, `Accounts/`, `RefundTests.cs`, the README section and `docs/usage/repeatable-operations.md`) against questions 1–15 of `development.coding-conventions`, R40/R41/R43, `docs/usage/domain-driven-design.md` step 1, and neighbours `Ordering/` and `Wallets/` (`Patterns/`), and fix all violations:
- Make `RefundOrder` an aggregate (`AggregateRoot<Guid>`) raising domain events mapped to integration events at the module boundary, instead of a plain class with `ApproveRefundHandler` creating and publishing `RefundApproved`.
- Keep `Domain/` free of messaging, persistence and authorization (`Refusal` from `NEvo.Ddd` instead of `MessageRefusedException`; separate `Shop` and application not-found exceptions from `RefundOrder`).
- Separate authorization (`ShopScope`, `ApproveRefunds`, `RefundBindings`) into `Refunds/Authorization/` and endpoints into `Refunds/RefundsEndpoints.cs`, leaving `Refunds/RefundsModule.cs` for registration only.
- Move host composition (`RefundsHostRegistration`) out of `Shop.Refunds` (outside both `Refunds` and `Accounts`) and break the circular dependency between `Refunds` and `Accounts`.
- Update `docs/usage/repeatable-operations.md` to match the corrected model and structure, and compile and run the changed snippets.
- Preserve all guarantees held by `RefundTests` (one effect, identical replay answer, atomic rollback of order, account entry and operation, permission re-checked on replay, and audit records).

Apply D-18 module layout to all modules in Concepts (`Ordering`, `Refunds`, `Accounts`, `Invoicing` from `Domain.cs`/`InvoiceCommands.cs`/`InvoiceQueries.cs`/`Reports.cs`/`Registration.cs`, `Wallets` from `Patterns/` with `MoneyTransfer` in `Domain/Services` and `ITransferFeePolicy` with its variants in `Domain/Policies`, and `Configuration` from `ConfigurationAudit.cs`). Keep single-technique files that are not modules (`DirectTransactionalExecution.cs`, `NestedExecution.cs`) as single files and explain this in the README. Replace placeholder work and task folds in `DirectTransactionalExecution` and `NestedExecution` with meaningful simple examples. Replace any private audit in `ConfigurationAudit` with NEvo audit. Remove archived references, explain the purpose and limits of each example in its README, and fix broken doc links across `docs/` (including `docs/usage/domain-driven-design.md` and `docs/development/coding-conventions.md`). Run both walkthroughs and Concepts tests including `RefundTests`.

## IamConsole, architecture checks and Dockerfiles

In `examples/IamConsole/NEvo.IamConsole.Host` (a host), move its example permissions into `Authorization/`; nothing else moves. Check the console independently with `dotnet build examples/IamConsole/NEvo.IamConsole.Host` after `npm run build` in `web/iam`.

Add architecture checks across all examples (including hosts outside the solution) for cross-example project and linked-source references, handler registration where applicable, service-provider dependencies, and D-18 type/namespace rules (`*.Authorization` for permissions/scopes/bindings, and `Domain/` taking nothing from messaging, persistence or authorization except the documented EventSourcing aggregate exception). Use types and references with deliberate failing negative controls.

Review every example Dockerfile, including `COPY` sources and build stages, for dependencies on another example. Record the result for each image, including the standalone IAM host.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep every example runnable. Use R44 tests with separate preparation, action and checks, names `What_When_Expected` and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Answer questions 5–15 of `development.coding-conventions` with evidence. Run `dotnet build` then `dotnet test` synchronously at the root.

Run `nevo-specflow docs check` and refresh indexes with `--write` if needed.
