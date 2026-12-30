# NEvo concept examples

Small examples of patterns that the applications under `examples/` (`BookingSystem`, `EventSourcing`, `IamConsole`) do not show
on their own. Those applications are the primary reference; look there first.

The project builds with nullable reference types and warnings as errors against the real packages, and
`tests/NEvo.Examples.Concepts.Tests` runs the examples. Documentation links to these files instead of copying code.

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
