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
| `Registration.cs` | §7 `Common`, `LocalRoles` and the `Endpoints` HTTP edge check |

The embedded-IAM registration (`UseNevoIam`, `AddNevoIam`, `MapNevoIam`) arrives with `reference-example-iam`.
