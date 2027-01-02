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

## Layout

Each module stands in a folder of its own, with the folders every module under `examples` has
([layout of a module](../../../docs/development/coding-conventions.md#layout-of-a-module)): `Ordering/`, `Refunds/`,
`Accounts/`, `Invoicing/`, `Wallets/` and `Configuration/`. This project has no application of its own, so what a host
composes is in `Hosts/`.

Two files stay single files in the root, because each shows one technique and is no module:
`DirectTransactionalExecution.cs` and `NestedExecution.cs`. Both use the invoices of `Invoicing/`.

## Repeatable operations

**Purpose:** a repeatable write command (`ApproveRefund`) on an aggregate, whose result reaches a second module (`Accounts`)
in the same transaction, next to an ordinary command (`RenameShop`) that needs none of the version, operation-store,
permission or audit machinery. The full guide to every stage, HTTP status and retention rule is
[Repeatable operations](../../../docs/usage/repeatable-operations.md).

**Limits:** `RenameShop` only asks for a signed-in caller; any of them may rename any shop. There is no way to create an
order or a shop over HTTP, the tests seed them. The host has no migrations.

| File | What it shows |
|---|---|
| `Refunds/Domain/RefundOrder.cs` | Aggregate that decides (`refund.already-approved`, `refund.invalid-amount`, `refund.more-than-paid`) and raises `RefundApproved` |
| `Refunds/UseCases/ApproveRefund.cs` | `IRepeatableMessage`, `[RequirePermission<ApproveRefunds>]`, `[Audited]`, scoped read, `RequireVersion`, `VersionOf` and the dispatch of the domain events |
| `Refunds/UseCases/RenameShop.cs` | A plain command handler with no version, operation id, result, permission or audit |
| `Refunds/Integration/RefundsIntegrationEvents.cs`, `Refunds/Contracts/` | The domain event becomes `RefundWasApproved`, which others may use |
| `Refunds/Authorization/` | Scope, permission and bindings |
| `Refunds/Persistence/RefundsDbContext.cs` | `HasVersion()`, `IOperationDbContext`, the operation and audit tables |
| `Refunds/RefundsModule.cs`, `Refunds/RefundsEndpoints.cs` | `AddRefunds()` and `MapRefunds()` |
| `Accounts/` | A second module with its own `DbContext`; it knows of Refunds only its contracts |
| `Hosts/RefundsHost.cs` | One connection shared by both contexts, so the order, the account entry and the operation commit together |

A host adds its own authentication scheme (JWT, cookie or a test scheme), database connection and provider, and access
source (`UseLocalRoles`, `UseNevoIam` or `UseAccessProvider`) when it calls `RefundsHost.Configure(...)` and
`RefundsHost.Map(app)`. `tests/NEvo.Examples.Concepts.Tests/RefundTests.cs` calls exactly that over HTTP.

```bash
dotnet test tests/NEvo.Examples.Concepts.Tests --filter FullyQualifiedName~Refund
```

## Invoicing: authorization and transactions

**Purpose:** scoped and unscoped permissions on commands, queries and an HTTP endpoint, with local roles or embedded IAM,
and the same application code in both. **Limits:** the invoices have only the rules the examples need, and the host has no
migrations and no way to create an IAM account.

| Where | What it shows |
|---|---|
| `Invoicing/Authorization/` | The `company` scope, permissions and bindings |
| `Invoicing/UseCases/` | One file for each operation: paging, sums, reading one resource, create, change, move, delete, bulk delete and update, an unscoped permission |
| `Invoicing/InvoicingModule.cs`, `InvoicingEndpoints.cs` | Registration and the one HTTP endpoint |
| `Hosts/InvoicingHost.cs` | `Common`, `LocalRoles`, `EmbeddedIam` and `Endpoints` |
| `DirectTransactionalExecution.cs` | Transactions without Messaging: a caller-scope block, a unit with its own transaction, a retried job |
| `NestedExecution.cs` | Messaging and direct execution in one transaction, in both directions |

## Configuration: audit

**Purpose:** the audit of a configuration tool: what is recorded, what is left out, a write exemption and reading the trail.
**Limits:** `Hosts/ConfigurationHost.cs` composes the store and the audit only. A host that dispatches the messages of the
module calls `AddConfiguration()` and adds authorization with `AddMessageAuthorization()`; without that nothing checks
their permissions. The host has no authentication.

## Wallets: domain-driven design

**Purpose:** the patterns of a domain, independent of the Booking System; none needs a base class or an interface of NEvo
for domain services, policies, factories or specifications. **Limits:** no host and no endpoint; a wallet is opened by the
factory only.

| File | What it shows |
|---|---|
| `Wallets/Domain/Money.cs` | Value object |
| `Wallets/Domain/Wallet.cs` | Aggregate with a typed id and a factory method |
| `Wallets/Domain/Services/MoneyTransfer.cs` | Domain service |
| `Wallets/Domain/Policies/TransferFeePolicy.cs` | Domain policy |
| `Wallets/Persistence/WalletSpecifications.cs` | Specification |
| `Wallets/Persistence/WalletQueries.cs` | Repository: a few queries of the `DbContext` that load through the permission |
| `Wallets/UseCases/TransferMoney.cs` | The command that puts them together |

## Ordering: announcing integration events

**Purpose:** the ways to make integration events of domain events. **Limits:** the shop stores nothing and has no handler
of a command; the tests dispatch the events of an aggregate.

| File | What it shows |
|---|---|
| `Ordering/Domain/` | The aggregates and their domain events |
| `Ordering/Contracts/OrderingEvents.cs` | The integration events, which take no type of the domain |
| `Ordering/Integration/CancelOrder.cs` | Two mappings of one domain event, one of them with the aggregate |
| `Ordering/Integration/PlaceOrder.cs` | A mapper of the events alone: a header with its lines |
| `Ordering/Integration/ChangeOrder.cs` | A mapper with the aggregate: one event with the lines that are left |
| `Ordering/Integration/MoveStock.cs` | A mapper: a summary of the moves of one dispatch |
| `Ordering/OrderingModule.cs` | The one call that registers the module |
