# NEvo concept examples

Small examples of patterns that the applications under `examples/` (`BookingSystem`, `EventSourcing`, `IamConsole`) do not show
on their own. Those applications are the primary reference; look there first.

The project builds with nullable reference types and warnings as errors against the real packages, and
`tests/NEvo.Examples.Concepts.Tests` runs the examples. Documentation links to these files instead of copying code.

## Running the examples

Build the concept examples and run their test suite from the repository root:

```bash
dotnet build examples/Concepts/NEvo.Examples.Concepts/NEvo.Examples.Concepts.csproj
dotnet test tests/NEvo.Examples.Concepts.Tests
```

## Repeatable operations

`Refunds/` and `Accounts/` form the complete runnable path for a repeatable write command (`ApproveRefund`) that publishes
an integration event to a second module (`Shop.Accounts`), alongside an ordinary command (`RenameShop`) that needs none of
the version, operation-store, permission or audit machinery. For the full guide to every stage, HTTP status and retention
rule, see [Repeatable operations](../../../docs/usage/repeatable-operations.md).

| File | What it shows |
|---|---|
| `Refunds/RefundOrder.cs` | Entity with business rules (`refund.already-approved`, `refund.invalid-amount`, `refund.more-than-paid`), `Shop` and not-found errors |
| `Refunds/RefundsDbContext.cs` | Single host `DbContext` with `HasVersion()`, `IOperationDbContext`, `ApplyOperationConfiguration("operations")` and `ApplyNevoAudit("audit")` |
| `Refunds/ApproveRefund.cs` | `ApproveRefund : Command<ApprovedRefund>, IRepeatableMessage`, `[RequirePermission<ApproveRefunds>]`, `[Audited("refunds.approve")]`, scoped read via `IAuthorizer`, `RequireVersion`, `VersionOf` and publishing `RefundApproved` |
| `Refunds/RenameShop.cs` | Plain `ICommandHandler<RenameShop>` with no version, operation id, result, permission or audit |
| `Refunds/RefundsModule.cs` | `ShopScope`, `ApproveRefunds`, `RefundBindings`, `AddRefunds()` (refunds handlers) and `MapRefunds()` (`MapCommandEndpoint` with `RequireAuthorization()`) |
| `Accounts/AccountsModule.cs` | Separate `Shop.Accounts` module (`AccountEntry`, `RecordApprovedRefundAccountEntryHandler` handling `RefundApproved`, and `AddAccounts()`) |
| `Refunds/RefundsHostRegistration.cs` | Complete host composition (`Configure` and `Map`): `RefundsDbContext`, `AddEntityFrameworkTransactions`, `AddTransactionalExecution`, `AddTransactionalMessaging` (with conflict retry), `AddMessages`, `AddCommands`, `AddEvents`, `AddOperations`, `AddEntityFrameworkOperations`, `AddRefunds`, `AddAccounts`, `AddNevoAuthorization` (permission, bindings, EF queries, HTTP identity, message authorization), `AddNevoAudit`, `UseAuthentication`, `UseAuthorization`, and `MapRefunds` |

A host only adds its own authentication scheme (e.g. JWT, cookie or test auth), database provider, and access source
(`UseLocalRoles`, `UseNevoIam`, or `UseAccessProvider`) when calling `RefundsHostRegistration.Configure(...)` and
`RefundsHostRegistration.Map(app)`. End-to-end HTTP tests exercising this host composition (success, replay, stale version,
all business refusals, wrong shop including a caller holding both shops, denial, revoked rights, replay after later changes,
rollback, one accounts entry and plain `RenameShop`) live in `tests/NEvo.Examples.Concepts.Tests/RefundTests.cs`.

```bash
dotnet test tests/NEvo.Examples.Concepts.Tests --filter FullyQualifiedName~RefundTests
```

## Authorization, transactions and audit

Compiled versions of the consumer examples of the IAM specification's public API draft ("Consumer usage examples"), and of the
steps of the audit guide. The tests run them on SQLite.

| File | api-draft section |
|---|---|
| `Domain.cs` | §0 Domain, permissions and bindings |
| `Reports.cs` | §1 Basic unscoped authorization |
| `InvoiceQueries.cs` | §2 Scoped collection reads and §3 reading a single resource |
| `InvoiceCommands.cs` | §4 Create, update, delete |
| `DirectTransactionalExecution.cs` | §5 Direct transactional execution (no Messaging involved) |
| `NestedExecution.cs` | §6 Nested Messaging and direct transactional execution (both directions) |
| `Registration.cs` | §7 `Common`, `LocalRoles`, `EmbeddedIam`, and `Endpoints` (the HTTP edge check and `MapNevoIam`, for embedded IAM only) |

`ConfigurationAudit.cs` shows the audit of a configuration tool: what is recorded, what is left out, and reading the trail.

## Domain-driven design

Examples of their own, independent of the Booking System; none needs a base class or an interface of NEvo for domain
services, policies, factories or specifications.

| File | What it shows |
|---|---|
| `Patterns/Money.cs` | Value object |
| `Patterns/Wallet.cs` | Aggregate with a typed id and a factory method |
| `Patterns/MoneyTransfer.cs` | Domain service |
| `Patterns/TransferFeePolicy.cs` | Domain policy |
| `Patterns/WalletSpecifications.cs` | Specification |
| `Patterns/WalletPersistence.cs` | Repository: a `DbContext` with a few queries that load through the permission |
| `Patterns/TransferMoney.cs` | The command that puts them together |

The shop in `Ordering/` shows the ways to announce integration events:

| File | What it shows |
|---|---|
| `Ordering/Contracts.cs` | The integration events, which take no type of the domain |
| `Ordering/CancelOrder.cs` | Two mappings of one domain event, one of them with the aggregate |
| `Ordering/PlaceOrder.cs` | A mapper of the events alone: a header with its lines |
| `Ordering/ChangeOrder.cs` | A mapper with the aggregate: one event with the lines that are left |
| `Ordering/MoveStock.cs` | A mapper: a summary of the moves of one dispatch |
| `Ordering/OrderingModule.cs` | The one call that registers the module |
