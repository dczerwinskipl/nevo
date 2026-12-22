# NEvo documentation samples

Compiled versions of the consumer examples of the IAM specification's public API draft ("Consumer usage examples"). The
project builds with nullable reference types and warnings as errors against the real packages, and
`tests/NEvo.Documentation.Samples.Tests` runs them on SQLite. Documentation links to these files instead of copying code.

| File | api-draft section |
|---|---|
| `Domain.cs` | §0, the pieces §5 needs: `Invoice`, `ShopDbContext`, `CreateInvoices`, `InvoiceTarget` and its binding |
| `DirectTransactionalExecution.cs` | §5 Direct transactional execution (no Messaging involved) |
| `Registration.cs` | §7 `Common`, plus an interim local-roles registration |

Later slices add §0–§4 and §6 (`authorization-consumer-api`) and the embedded-IAM registration (`reference-example-iam`).
