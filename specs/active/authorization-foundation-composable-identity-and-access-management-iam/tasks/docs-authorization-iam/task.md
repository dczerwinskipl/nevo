# Durable documentation for authorization, transactions and IAM

Replaces the cancelled Task `document-authorization-and-iam`, with the same scope plus the
DEC-19/20/21 documentation (architecture "Documentation & verification impact"). Docs-only
Task (AC12, AC13). Moves the authoritative knowledge from the Specification into `docs/`. No
`.cs` or `.csproj` changes. Package reference docs, `transaction-model.md` and the
`NEvo.Transactions` reference were written by the implementation Tasks; check them for
consistency here. **Usage docs are built from the compiled samples project** (api-draft
examples §0–§7, F11): reference its files or include its code. Never hand-copy snippets that
can drift.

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
| New `docs/usage/iam-security-and-deployment.md` (guide; id per docs conventions) | Security model of embedded IAM: account protections and MFA rule, the audit coverage table and what is never recorded, the ownership split (Identity module / authentication integration / host), and the production deployment checklist for the host (HTTPS, certificates and secret rotation, database-level audit protection, infrastructure audit, rate-limit and proxy settings), bootstrap and recovery (DEC-15, DEC-16, architecture §7 and §7a) |
| `docs/usage/authorization.md` (IAM part) | Subject keys (`kind:id`; many assignments and grants per subject), explicit bootstrap grants and delegation (DEC-17): `Iam:Bootstrap:Grants`, replay and recovery, no automatic grants, no administrator exemption from anti-escalation |
| `docs/usage/authorization.md` (IAM deployment section, DEC-18) | The supported persistence: a relational provider, the IAM database same as or separate from business data, migrations, no business use of `IamDbContext`, no IAM/business atomicity, IAM commands dispatched as their own messages, failure-audit monitoring (`nevo-iam-audit` health check, `nevo.iam.audit.failure_write_errors` counter), and the providers the protocol revocation was verified on |
| `docs/development/messaging-pipeline.md` | The IAM handler stages 150/460 contributed by `NEvo.Iam` and why they sit there; that IAM outcome audit uses the transactions lifecycle observer, not message stages (§7b, DEC-19); the Messaging transaction and retry middlewares as adapters over the engine |
| Levels 4–6 | A short design note in the usage or architecture docs pointing to the remote access contract draft, tenancy and standalone composition (architecture §8), marked as not built |

## Owner follow-up

- Regenerating `docs/index.generated.md` and `docs/index.generated.json` needs
  `nevo-specflow docs check --write`, which agent attempts cannot run (notes 6bcab939,
  bd478cf3). Report a stale-index result as owner follow-up; it does not block the Task.

## Verification

- `nevo-specflow docs check` passes, apart from the stale generated indexes (owner
  follow-up).
- Every API name in the updated docs exists in the code (spot-check against `src/`), and
  every usage snippet comes from the samples project.
