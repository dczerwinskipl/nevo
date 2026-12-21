# Durable documentation for authorization and IAM

Docs-only Task (AC12, AC13). Moves the authoritative knowledge from the Specification into
`docs/`. No `.cs` or `.csproj` changes. Package reference docs were updated by the implementation
Tasks; check them for consistency here.

## Scope

| Document | Change |
|---|---|
| `docs/decisions/ADR-0002-authorization-model.md` (new) | DEC-01 grant-centric snapshot, DEC-03 grant algebra, DEC-08 context propagation; context, alternatives, consequences |
| `docs/development/architecture-overview.md` | Module map: authorization maturity, `NEvo.Authorization.EntityFramework` and the three `NEvo.Iam*` packages |
| `docs/development/package-boundaries.md` | New graph and four nodes; OpenIddict and Identity only in `NEvo.Iam.Identity`; EF Core among the authorization packages only in `NEvo.Authorization.EntityFramework` and `NEvo.Iam*` |
| `docs/development/extension-points.md` | `IAccessProvider`, `IExecutionIdentitySource`, `IInboundHeaderPolicy`, `IAuthorizedQueryExecutor`, scope bindings and conditions |
| `docs/usage/authorization.md` | Rewritten: definitions, registration, message, handler and direct checks, collection queries, the Invoice scenarios, local roles, embedded IAM, background jobs, snapshot freshness, TOCTOU guidance, lazy-loading and raw-SQL caveats |
| `docs/usage/choosing-packages.md`, `docs/usage/example-app-walkthrough.md` | Rewritten for the new packages and example |
| `docs/reference/packages/classification.md` | New packages classified |
| `docs/project/known-issues.md` | Final pass: the resolved entries ("PermissionName not checked", "validator-type check disabled", "500 not 403") removed or marked resolved; ServiceB entry updated |
| New `docs/usage/iam-security-and-deployment.md` (guide; id per docs conventions) | Security model of embedded IAM: account protections and MFA rule, the audit coverage table and what is never recorded, the ownership split (Identity module / authentication integration / host), and the production deployment checklist for the host (HTTPS, certificates and secret rotation, database-level audit protection, infrastructure audit, rate-limit and proxy settings), bootstrap and recovery (DEC-15, DEC-16, architecture §7 and §7a) |
| `docs/usage/authorization.md` (IAM part) | Subject keys (`kind:id`; many assignments and grants per subject), explicit bootstrap grants and delegation (DEC-17): `Iam:Bootstrap:Grants`, replay and recovery, no automatic grants, no administrator exemption from anti-escalation |
| `docs/usage/authorization.md` (IAM deployment section, DEC-18) | The supported persistence: a relational provider, the IAM database same as or separate from business data, migrations, no business use of `IamDbContext`, no IAM/business atomicity, IAM commands dispatched as their own messages, failure-audit monitoring (`nevo-iam-audit` health check, `nevo.iam.audit.failure_write_errors` counter) |
| `docs/development/messaging-pipeline.md` | The IAM stages contributed by `NEvo.Iam`: message stages 350/410/510 and handler stages 150/460, and why they sit there (§7b) |
| Levels 4–6 | A short design note in the usage or architecture docs pointing to the remote access contract draft, tenancy and standalone composition (architecture §8), marked as not built |

## Verification

- `nevo-specflow docs check` (with `--write` if the indexes need updating) passes.
- Every API name in the updated docs exists in the code (spot-check against `src/`).
