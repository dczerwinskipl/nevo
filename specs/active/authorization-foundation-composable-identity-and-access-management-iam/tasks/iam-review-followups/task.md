# Follow-ups from the Task reviews: inbox next to embedded IAM, failure counter and small corrections

Delivers architecture §7g (DEC-35, DEC-30, DEC-31): the points the Task reviews left open. It is the
last code of this Specification. No new package, public type, option, signature or migration.

## Scope

### 1. An EF inbox takes no part in a transaction on another database (DEC-35, note a76a7b0c)

`EntityFrameworkMessageInbox` (`src/NEvo.Messaging.EntityFramework`). The table in §7g is binding, and
the connection is checked first:

| # | Active EF transaction and inbox context | Result |
|---|---|---|
| 1 | No active EF transaction | As today |
| 2 | Same `DbConnection` object, **whatever the registration** | Joins and deduplicates, as today |
| 3 | Another connection, context registered for **another store** | Takes no part (new) |
| 4 | Another connection, context registered for the transaction's store or for none | `TransactionGuaranteeException` and rollback, as today |

- **Row 3:** `IsAlreadyProcessedAsync` answers `false`; `RegisterProcessedAsync` writes nothing, so it
  does not flush pending changes of the inbox context either; the transaction is not marked
  rollback-only. This applies to the message-level and the handler-level inbox.
- The answer to "is this row 3" comes from an **internal** member of NEvo's coordinator
  implementation in `NEvo.EntityFramework`, which holds `EfStoreRegistry`. `IEfTransactionCoordinator`
  does not change; with any other implementation the behaviour stays as today. The rule knows nothing
  about IAM.
- The **outbox** does not change: a context that cannot join is still rejected.
- **Example:** remove `Iam/BusinessInbox.cs` and `AddBusinessInbox` from ServiceA and use
  `AddEntityFrameworkInbox<ExampleDbContext>()` alone.

### 2. Password change and the failure counter (DEC-30, note 1caaa01c)

`ChangePasswordAsync` no longer resets the failure counter of an account **with MFA enabled**. For an
account without MFA the reset stays. A valid code in `RemoveMfaAsync` still resets it.

### 3. Identity permissions without `AddNevoIamIdentity` (DEC-31, note 8d494b70)

Startup fails with `AuthorizationConfigurationException` when a registered permission **type** is
defined in an IAM assembly (`IamDefinitions.ManagementAssemblies`) but is not a known management
permission. The message names the permission and `AddNevoIamIdentity`. The defining type decides, never
an id prefix. `PermissionRegistry` keeps the defining type of each permission, readable through an
internal member; `IPermissionRegistry` does not change.

### 4. Enrollment code from a `system` identity (note 31d723bd)

`IssueMfaEnrollmentCode` is refused with a validation error when the effective issuer is neither a
user nor a service. The message points to `IIamMfaEnrollmentAuthorization.CreateCodeAsync`.

### 5. Tests that depend on order or prove too little

- **T26 (note 704dd311):** move `ExampleHostTests` from `NEvo.Iam.Identity.Tests` to
  `NEvo.ExampleApp.Tests`, with the trait `Category=SqlServer`.
  - It keeps the **SQL Server composition of the example host**. Do not suppress EF's warning about
    many service providers, neither in the host nor in the test.
  - `IdentityBrowser` takes an `ExampleIdentityHost` today, which uses SQLite and ignores that
    warning. Adapt the browser helper, for example to take an `HttpClient`; do not run T26 on
    `ExampleIdentityHost`.
  - Link the shared `SqlServerDatabase.cs`, do not copy it. The test project may reference
    `Microsoft.EntityFrameworkCore.SqlServer`; its version is already in `Directory.Packages.props`.
  - Name `NEvo.ExampleApp.Tests` in the comment of `.github/workflows/dotnet.yml`.
- **H4 (note 803c0923):** the client written to the store gets the `offline_access` scope
  permission, so that only the redirect policy can refuse the request.
- **DEC-34 per-role filter (note ab5fc779):** reader and editor, scope A, restriction B on
  `invoices.update`: the reader keeps `invoices.read`, the editor gets nothing.
- **`PackageBoundaryTests` (note 0d1c43ac):** the hosting abstractions are allowed for
  `NEvo.Authorization` only, not for `NEvo.Transactions` or `NEvo.Audit`.

### 6. Text

- The XML comment of `AssignFromClaim(string, Action<AssignmentBuilder>)`: each role gets the
  restrictions of the permissions it grants, and a restriction no role grants disables the claim source
  (note ab5fc779).

## Tests

| # | Test | Project |
|---|---|---|
| H19 | With MFA: wrong codes for `RemoveMfaAsync` with successful password changes between them → locked out at the threshold. Without MFA: wrong current passwords, then a password change → the counter is reset | `NEvo.Iam.Identity.Tests` |
| H20 | An embedded host with the permissions of `NEvo.Iam.Identity` but without `AddNevoIamIdentity` → startup fails and names the permission; the same host with it starts | `NEvo.Iam.Identity.Tests` |
| H21 | `IssueMfaEnrollmentCode` by a `system` identity that holds `iam.accounts.manage` → refused, no code stored, the account's counter unchanged | `NEvo.Iam.Identity.Tests` |
| H22 | `ResetAccountMfa` on an account with failures, and on a locked one → `AccessFailedCount` and `LockoutEnd` unchanged | `NEvo.Iam.Identity.Tests` |
| I1 | Row 3 → the handler's change commits, no inbox row is written, a second delivery runs again | `NEvo.Messaging.EntityFramework.Tests` |
| I2 | Rows 1, 2 and 4, and the outbox on another connection → as stated. Row 2 includes a context registered for **another** store on the **same** connection: the second delivery is recognised, and the inbox row rolls back with the handler. The existing mismatch tests pass **unchanged** | `NEvo.Messaging.EntityFramework.Tests` |
| I3 | ServiceA with the handler-level inbox and embedded IAM: an IAM command succeeds; a business command delivered twice runs once | `NEvo.ExampleApp.Tests` |
| T26 | The whole project, with `ExampleHostTests` last → passes | `NEvo.ExampleApp.Tests` |

- **Before the change:** H19 (the MFA case), H20, H21, I1 and I3 (without the workaround) must fail
  against the current code. The I2 case "another store, same connection" is a **regression guard**: it
  must pass before the change and after it. H22 passes before the change too. Report these results.

## Docs

| Document | Change |
|---|---|
| `docs/reference/packages/NEvo.Messaging.EntityFramework.md`, `docs/usage/inbox-outbox.md`, `docs/development/inbox-outbox.md`, `docs/reference/packages/NEvo.Iam.md` | The four rows; that a message in row 3 is **not deduplicated** and why; that the outbox does not change |
| `docs/usage/example-app-walkthrough.md`, the example's `WALKTHROUGH.md` | The workaround is gone. The audit call is `GET /iam/audit?take=100` (note 0d1c43ac) |
| `docs/project/known-issues.md` | Remove "An inbox in a business database breaks embedded IAM commands". The entry about client-credentials authentication stays |
| `docs/reference/packages/NEvo.Iam.Identity.md` | The counter on a password change; the `system` issuer; that its permissions need `AddNevoIamIdentity` |
| `docs/development/testing-strategy.md`, `docs/development/local-setup.md` | `NEvo.ExampleApp.Tests` among the projects with SQL Server tests, and how to run `ExampleHostTests` |
| `docs/development/coding-conventions.md` | `IEventStreamStore` instead of `IEventStore` (note 9b011f13) |

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
- **The SQL Server tests must run**, not only be reported as skipped: with `NEVO_TEST_SQLSERVER` set or
  LocalDB installed, `dotnet test <project> --filter Category=SqlServer` for `NEvo.Iam.Tests`,
  `NEvo.Iam.Identity.Tests` and `NEvo.ExampleApp.Tests`. Report the server and the counts of passed and
  skipped tests. Without a server the Task is not verified.
- T26 with `ExampleHostTests` last: use a test collection order for the check and say how it was done.
