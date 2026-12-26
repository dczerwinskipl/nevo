# Durable documentation for authorization, transactions, audit and IAM

Replaces `docs-auth-iam-final`, with the same scope plus the identity hardening (DEC-29 to
DEC-33), local-role restrictions (DEC-34), scoped claims (DEC-28) and the documentation gaps found
in the Task reviews (below). It includes the DEC-24 extension guide and a consistency pass over
the DEC-23 and DEC-25 to DEC-27 documentation. It covers the DEC-19 to DEC-22
documentation (architecture "Documentation & verification impact", `audit.md` §12) too. Docs-only Task (AC12, AC13): it moves the authoritative knowledge
from the Specification into `docs/`, with no `.cs` or `.csproj` changes.
- **Check, don't rewrite.** The implementation Tasks wrote the package reference docs,
  `transaction-model.md`, the `NEvo.Transactions` reference, `docs/usage/audit.md` and the
  three NEvo.Audit package references (`audit-foundation`). Check them here for consistency
  and link to them; do not duplicate them.
- **Usage docs come from the compiled samples project** (api-draft examples §0–§7 and
  `audit.md` §11, F11): reference its files or include its code. Never hand-copy snippets
  that can drift.

## Scope

| Document | Change |
|---|---|
| `docs/decisions/ADR-0002-authorization-model.md` (new) | DEC-01 grant-centric snapshot, DEC-03 grant algebra, DEC-08 context propagation; context, alternatives, consequences |
| `docs/development/architecture-overview.md` | Module map: authorization maturity, `NEvo.Authorization.EntityFramework`, `NEvo.Transactions` and the three `NEvo.Iam*` packages |
| `docs/development/package-boundaries.md` | Final graph and nodes, including `NEvo.Transactions`; OpenIddict and Identity only in `NEvo.Iam.Identity`; EF Core among the authorization packages only in `NEvo.Authorization.EntityFramework` and `NEvo.Iam*` |
| `docs/development/extension-points.md` | `IExecutionLifecycleObserver`, `ITransactionProvider`, `IAccessProvider`, `IExecutionIdentitySource`, `IInboundHeaderPolicy`, `IAuthorizedQueryExecutor`, scope bindings and conditions; the `*.Extensibility` namespaces as the audience boundary (DEC-21) |
| `docs/development/transaction-model.md` | Consistency pass over the foundation Task's rewrite: one engine and policy model, closure vs service-resolved choice rule, composition in both directions, the lifecycle observer |
| `docs/usage/authorization.md` | Rewritten from the samples: definitions, registration, message, handler and direct checks, the handle-free common path (`For<P>().Query(..)` with typed operators), `Option` terminals and `RequireSome`, the advanced handle, `Then` and the shape rules, the Invoice scenarios, local roles, embedded IAM, background jobs, snapshot freshness, TOCTOU guidance, lazy-loading and raw-SQL caveats, why no `IQueryable` is returned |
| `docs/usage/` transactional execution (in `authorization.md` or a guide per the docs conventions) | Direct `ITransactionalExecutor` usage from samples §5–§7: closure vs service-resolved, `RequiresNew`, retry for re-executable units only, nesting with Messaging |
| `docs/usage/choosing-packages.md`, `docs/usage/example-app-walkthrough.md` | Rewritten for the new packages and example |
| `docs/reference/packages/classification.md` | New packages classified, including `NEvo.Transactions` |
| `docs/project/known-issues.md` | Final pass: the resolved entries ("PermissionName not checked", "validator-type check disabled", "500 not 403") removed or marked resolved; ServiceB entry updated |
| New `docs/usage/iam-security-and-deployment.md` (guide; id per docs conventions) | Security model of embedded IAM: account protections and MFA rule, the audit coverage table and what is never recorded, the ownership split (Identity module / authentication integration / host), and the production deployment checklist for the host (HTTPS, certificates and secret rotation, database-level audit protection, infrastructure audit, rate-limit and proxy settings), bootstrap and recovery (DEC-15, DEC-16, architecture §7 and §7a), starting several hosts together and approving a system-role upgrade (DEC-26, DEC-27, §7e; link the sections written by `iam-startup-sync` and `iam-system-role-upgrade`). Also §7f: management access needs `amr=mfa` and what an external identity provider must send, trusted redirect URIs as a required production setting, the enrollment of the first administrator and the MFA recovery flow (link the sections written by the hardening Tasks) |
| `docs/usage/authorization.md` (IAM part) | Subject keys (`kind:id`; many assignments and grants per subject), explicit bootstrap grants and delegation (DEC-17): `Iam:Bootstrap:Grants`, replay and recovery, no automatic grants, no administrator exemption from anti-escalation |
| `docs/usage/authorization.md` (IAM deployment section, DEC-18) | The supported persistence: a relational provider, the IAM database same as or separate from business data, migrations, no business use of `IamDbContext`, no IAM/business atomicity, IAM commands dispatched as their own messages, failure-audit monitoring (`nevo-audit` health check with store `nevo-iam`, `nevo.audit.failure_write_errors{store}` counter), that IAM audit is NEvo.Audit with IAM rules on top (link `docs/usage/audit.md`), and the providers the protocol revocation was verified on |
| `docs/usage/audit.md`, `NEvo.Audit*.md`, `package-boundaries.md` (audit nodes and naming rule), `extension-points.md` (audit extension points) | Consistency pass over `audit-foundation`'s docs; link them from `authorization.md`, `choosing-packages.md` and `architecture-overview.md` |
| `docs/development/messaging-pipeline.md` | The audit handler stages 150/460 contributed by `NEvo.Messaging.Audit` and why they sit there; that audit outcomes use the transactions lifecycle observer, not message stages (§7b, DEC-19, DEC-22); the Messaging transaction and retry middlewares as adapters over the engine |
| New `docs/development/iam-extensibility.md` (id per docs conventions) | Marked as **not built**: the five concepts the design keeps separate and the trusted execution context (architecture §8a, replacing the earlier "tenancy" design note), the extension requirements and constraints (§9), and the effective-access rule for contributors (§7c) |
| `NEvo.Iam.md`, `authorization.md`, `architecture-overview.md`, `persistence-development.md`, `testing-strategy.md`, `local-setup.md` (DEC-23, DEC-25 to DEC-27) | Consistency pass over what `iam-role-concurrency`, `iam-startup-sync`, `iam-system-role-upgrade` and `iam-effective-access` wrote; link `iam-extensibility.md` from the first three |
| `NEvo.Iam.md`, `NEvo.Iam.Identity.md`, `NEvo.Authorization.md`, `authorization.md` (DEC-28 to DEC-34) | Consistency pass over what `iam-mfa-enforcement`, `identity-mfa-recovery`, `identity-redirect-trust` and `local-role-restrictions` wrote, and over the scoped claim form (DEC-28) |
| Levels 4–6 | A short design note in the usage or architecture docs pointing to the remote access contract draft and standalone composition (architecture §8) and to `iam-extensibility.md`, marked as not built |

## Gaps found in the Task reviews

- **`NEvo.Iam.md`, isolation (note 96318ce7):** the documented conflict result
  (`IamConcurrencyConflictException`, never retried) is verified under `READ COMMITTED` only. Under
  stronger levels the protection holds, but the loser may get a deadlock or a provider error.
- **`testing-strategy.md`:**
  - "SQL Server tests" also names the system-role upgrade (note 7b726663, item 2) and the
    simultaneous use of an enrollment code;
  - the project list and the coverage table name `NEvo.Iam.Tests`, `NEvo.Iam.Web.Tests`,
    `NEvo.Iam.Identity.Tests` and `NEvo.ExampleApp.Tests`, and `NEvo.Web.Authorization.Tests` is no
    longer described as claims middleware (notes 4aeb3dfc, 502e978a).
- **`NEvo.Iam.Web.md`, "Responses" (note 4aeb3dfc):** a request that ASP.NET Core cannot bind is
  rejected before dispatch, normally with 400, and is not audited. Confirm it against the code or a
  test before writing it.
- **`package-boundaries.md` (note 4aeb3dfc):** the projects that use
  `Microsoft.EntityFrameworkCore.Sqlite` include `NEvo.Iam.Web.Tests`.
- **Removed type names (note 8fac7627):** search all of `docs/` for the legacy authorization types.
  The note lists the files. The names stay only where a text describes the removal.
- **`NEvo.Iam.md`, "What IAM adds to the audit log" (note fed028bf):** remove the row that says
  OpenIddict token and authorization changes do not count toward completeness. The rule is strict:
  such a change inside an operation needs that operation's own success record (`audit.md` §9). It
  must agree with "Completeness" in `NEvo.Iam.Identity.md`.

## Owner follow-up

- Regenerating `docs/index.generated.md` and `docs/index.generated.json` needs
  `nevo-specflow docs check --write`, which agent attempts cannot run. Report a stale-index result as owner follow-up; it does not block the Task.

## Verification

- `nevo-specflow docs check` passes, apart from the stale generated indexes (owner
  follow-up).
- Every API name in the updated docs exists in the code (spot-check against `src/`), and
  every usage snippet comes from the samples project.
