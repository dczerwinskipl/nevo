# NEvo documentation samples

Compiled versions of the consumer examples of the IAM specification's public API draft ("Consumer usage examples"). The
project builds with nullable reference types and warnings as errors against the real packages, and
`tests/NEvo.Documentation.Samples.Tests` runs them on SQLite. Documentation links to these files instead of copying code.

| File | api-draft section |
|---|---|
| `Domain.cs` | §0 Domain, permissions and bindings |
| `Reports.cs` | §1 Basic unscoped authorization |
| `InvoiceQueries.cs` | §2 Scoped collection reads and §3 reading a single resource |
| `InvoiceCommands.cs` | §4 Create, update, delete |
| `DirectTransactionalExecution.cs` | §5 Direct transactional execution (no Messaging involved) |
| `NestedExecution.cs` | §6 Nested Messaging and direct transactional execution (both directions) |
| `Registration.cs` | §7 `Common`, `LocalRoles`, `EmbeddedIam`, and `Endpoints` (the HTTP edge check and `MapNevoIam`, for embedded IAM only) |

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
| `Ordering/CancelOrder.cs` | Two mappings of one domain event, one of them with the aggregate |
| `Ordering/PlaceOrder.cs` | A mapper: a header with its lines |
| `Ordering/MoveStock.cs` | A mapper: a summary of the moves of one dispatch |
| `Ordering/OrderingModule.cs` | The one call that registers the module |
