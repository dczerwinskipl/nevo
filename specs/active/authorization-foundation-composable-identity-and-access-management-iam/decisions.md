# Decisions

## Context

The architecture gate approved the solution model on 2026-12-21. The owner then confirmed
in session that **every recommended answer** to the 11 direction questions in
`solution-options.md` is accepted. The owner added two instructions:

- "We can start the auth things from scratch." The current authorization packages are
  rewritten, not evolved. This confirms the requirements-step decision that no
  compatibility is required.
- "I don't want outdated packages." Every external package that this Specification adds or
  touches uses the latest stable version that supports `net10.0` at implementation time.

The owner decided the following earlier, in the requirements step:
- deliver levels 1–3;
- IAM goes in new `NEvo.Iam.*` src packages;
- the two security defects are fixed as the first Task.

## Options considered

`solution-options.md` compares three models: M1 (policy-centric on ASP.NET Core
Authorization), M2 (NEvo grant-centric access snapshot) and M3 (decision point with
partial evaluation). It also covers sub-decision options A1–A4, B-a/B-b/B-c, C1–C3,
D1/D2-designated/D3, L1–L3, E1–E3, F1–F3 and G1–G3. The rejection rationale is in that
document and is not repeated here.

## Approved decision & basis

| Id | Decision | Basis |
|---|---|---|
| DEC-01 | **M2, the grant-centric access snapshot.** NEvo owns the evaluator. ASP.NET Core Authorization is used only as an endpoint adapter in `NEvo.Web.Authorization`. | It meets every AC as written, including AC11. One binding serves point checks and filters. IAM stays ignorant of business CLR types. |
| DEC-02 | **A4 permission representation.** A permission is a type implementing `IPermissionDefinition` with a `static abstract` descriptor. Messages use the generic attribute `[RequirePermission<T>]`. The stable string id is independent of CLR names. | Single source. Typed attributes and calls. `GetAccessAsync<TPermission>()` needs no second type argument, because scope typing lives on dimensions, not on the permission. |
| DEC-03 | **B-c grant algebra: intersection before union.** A role assignment carries a scope restriction and optional per-permission restrictions that can only narrow it. Effective grants are OR across assignments and direct grants, and AND across dimensions within a grant. | Represents the Anna scenario with one role. Never broadens. |
| DEC-04 | **Undeclared dimension fails closed.** A grant that constrains a dimension the permission does not declare does not apply to that permission. IAM rejects such writes. Local configuration reports them at startup. A dimension the permission declares but the grant omits means no access, unless the grant is explicitly `Unrestricted`. | R-S4. It never silently drops an administrator's restriction. |
| DEC-05 | **No explicit deny and no inheritance in this delivery.** Grants are additive only. There are no composite roles and no scope hierarchy. | Filters never need negation. Both can be added later inside provider normalization. |
| DEC-06 | **E3 provider capabilities.** Providers declare `Grants` and `SubjectResolution`. A decision-only capability is reserved and not built. Requests a provider cannot serve fail closed. | It is the precondition for fail-closed delegation and for later decision engines. |
| DEC-07 | **C1 explicit enforcement plus an opt-in dev/test guard.** Handlers call `Query(…)` with a framework-owned terminal (`ToListAsync`, `CountAsync`, …, `ExecuteDeleteAsync`) and `EnsureAsync` explicitly. Shapes are limited to membership-preserving operators. Bulk updates run only when the provider executor proves, on the source's actual model mapping, that no target can change a path the permission's bindings or conditions read (otherwise rejected); scope changes use the per-resource checked path (R-F9). The guard fails a handler for a scoped permission whose access was never consulted. EF automatic filters are reserved for tenant isolation (level 5). | Operation-aware. No mandated data-access pattern. |
| DEC-08 | **Context propagation:** a trusted in-process actor/subject feature, plus **D1 across processes**. `NEvo.Messaging` core always strips reserved headers (`nevo-auth-*` only; no legacy `user-context` handling, because nothing is deployed yet and no backward compatibility is kept, owner decision 7e0dd525 on note f1bc47f3) at ingress, persist and restore. When `NEvo.Messaging.Authorization` is installed, an inbound `nevo-auth-*` header is **rejected**, because no sender is designated under D1. D3 (signed delegation) is designed for level 4. D2-designated is not built. | Closes R-D2 and the outbox-laundering path with the lowest rollout cost. Required regression scenarios are R1–R5 and R8. R6 and R7 apply only if delegation is later selected. |
| DEC-09 | **L1 bounded snapshot lifetime** (owner-approved semantics, reconfirmed 2026-12-21 by decision 31abd659 on note f9c74792). The authorization context (identity frame) is established with the execution context **without a provider call**. The snapshot is resolved **lazily**, when a permission-based authorization operation first needs it, and is shared within its frame (retries, in-process children). When it is older than `AccessSnapshotMaxAge` (default 5 minutes) and an operation needs it, it is **refreshed**, and the operation is evaluated with the refreshed data. Expiry alone never fails an operation. A failed refresh fails closed, and expired grants are never used. | Bounded staleness with no availability dependency for operations that do not need permissions. Transaction placement is a separate concern (architecture.md §3a), with remote-provider transaction policy deferred to the Level 4 specification by owner decision 5aa1d9eb. |
| DEC-10 | **F2 packaging:** `NEvo.Iam`, `NEvo.Iam.Web` and `NEvo.Iam.Identity`, plus `NEvo.Transactions` (the shared transactional execution foundation, DEC-19, DEC-20), `NEvo.Audit`, `NEvo.Audit.EntityFramework` and `NEvo.Messaging.Audit` (DEC-22) and `NEvo.Authorization.EntityFramework` (refs `NEvo.Authorization` and `Microsoft.EntityFrameworkCore.Relational`), which hosts the EF Core executor for authorized queries, including bulk delete/update (owner decision, api-and-design attempt 6). It uses Relational for the store-column metadata that the bulk-update proof needs (owner decision in the session, api-and-design attempt 9, on decision request 9ebf31ff). The foundation stays in the existing three authorization packages plus small changes to `NEvo.Messaging`, `NEvo.Messaging.Web` and `NEvo.Messaging.EntityFramework`. | Packages follow real dependencies. An app using an external IdP takes no OpenIddict. |
| DEC-11 | **G2 role templates.** An application-provided archetype is copied into an editable IAM role on first provisioning and never auto-updated. A changed template creates an audited *proposal* that an administrator applies. | R-S7: no deploy-time escalation. |
| DEC-12 | **Rewrite from scratch** (owner, this step). Every current public type in `NEvo.Authorization`, `NEvo.Messaging.Authorization` and `NEvo.Web.Authorization` is removed or replaced. Examples, tests and docs are rewritten. There are no shims and no migration guide. | Owner instruction. There are no consumers. |
| DEC-13 | **Current dependencies** (owner, this step). OpenIddict moves to the latest stable major that supports `net10.0`. The exact version is confirmed at implementation, and 5.6.0 is not kept. ASP.NET Core Identity uses the latest `10.0.x`. Every package added to or touched in `Directory.Packages.props` by this Specification is the latest stable, and NuGet audit is enabled for the new projects. | Owner instruction. Supported dependencies (R-S9). |
| DEC-14 | **The first Task fixes the R-D1 and R-D2 defects** in the current code, before the rewrite, with regression tests. This was the owner's decision in the requirements step. | The defects are closed immediately, independent of the rewrite. |
| DEC-15 | **Principal uniqueness and subject lookup** (owner, breakdown attempt 2, answering decision request b4b7daac). `(SubjectKind, SubjectId)` identifies a principal uniquely. That uniqueness does not apply to assignments, direct grants, audit records or bootstrap runs, where the pair is a non-unique lookup index. Further unique constraints express only a record's own business identity. No principal table is added only for uniqueness. Integration tests cover several assignments (different scopes) and several direct grants for one subject, role-derived and direct grants together, `user:x`/`service:x` isolation, and repeated audited bootstrap recovery. | One subject naturally holds many grants. Fixes the "unique composite index" wording in architecture.md §1a. |
| DEC-16 | **Account protections and the security audit boundary** (owner, breakdown attempt 2, answering decision request b4b7daac). The Identity module owns account lifecycle and protection policies, the authentication integration owns token and session security, and the host owns deployment security. There are mandatory protections for local accounts and MFA for privileged accounts in production. The security audit covers every supported security-sensitive operation: success atomic with its record, failures recorded even on rollback, no credential material. Details are in architecture.md §7a. | Secure defaults instead of leaving fundamental protections to each application (R-I6, R-I7, R-S8). |
| DEC-17 | **Explicit bootstrap grants** (owner decision f2d1a158 on decision request 6ac9d05c). `iam-administrator` holds only the IAM management permissions and never exempts its holder from anti-escalation. The optional `Iam:Bootstrap:Grants` lists registered **business** permissions (never the IAM management permissions of `NEvo.Iam`/`NEvo.Iam.Identity`, which come only from `iam-administrator`) that are granted directly to the bootstrap subject, each `Unrestricted` on its declared dimensions (never across tenant isolation or other independent boundaries). The grants, the nonce consumption, the role assignment and their audit records commit atomically. Invalid configuration, including an IAM management permission in the list, fails before any state write. Only a failure audit record is written, independently (§7b). A replayed nonce grants nothing. A later permission is never auto-granted: it comes only from a recovery run with a new nonce or from normal, anti-escalation-checked delegation. | Bootstrap is host-controlled trust establishment, not an authorization bypass. Preserves R-S7 and anti-escalation. |
| DEC-18 | **IAM persistence and transaction boundary** (owner decision b25fd908 on decision request 9ac71b90). One relational `IamDbContext` is the single persistence and local transaction boundary for IAM management, the durable audit records, and the built-in ASP.NET Core Identity and OpenIddict EF stores. The model is composed per module, so logical boundaries stay independent. The NEvo transaction coordinator (store `nevo-iam`) owns every transactional IAM operation. Identity and OpenIddict `SaveChangesAsync` calls join that transaction and never commit on their own. A success and its audit record commit atomically, and either failing rolls back everything. Failure audit is written once, from the owning boundary's **final** outcome (after retries and commit or rollback), through an independent scope, context and **audit-only** transaction, so it survives rollback. An uncertain commit is recorded as `OutcomeUnknown`, never as rolled back. Each IAM operation gets a logical entry (`OperationId`, captured actor and correlation) before enforcement, so denials are recorded. Only actual retries of the same message chain supersede earlier attempts (from the shared foundation's execution outcome tree, DEC-19); parallel siblings are kept, and outcomes of independently finalized transactions (`RequiresNew`, isolated boundaries) inside a superseded attempt are preserved and classified once by their own `OperationId`. Classification follows an explicit precedence, and the failure writer receives the finalized entry. Success-audit completeness is checked per operation, only for actual invocations with changes (never for inbox duplicates). Bulk DML is enforced per command execution; protocol bulk DML is allowed only for NEvo's tagged OpenIddict store operations. Pending tracked changes are flushed at every operation-scope boundary before completeness is decided. MFA sign-in issues only the two-factor challenge until a valid second factor commits. Sign-in failures and lockout transitions commit with their audit events, and cookies are issued only after a confirmed commit. A failure-audit write error is observable and never turns a failure into a success. Distributed transactions, compensation and asynchronous audit are excluded. Registration rejects incompatible persistence and store configurations, and an execution-time guard rejects writes outside the boundary before commit. The IAM database may be physically separate from business data, which never uses `IamDbContext`. Details and verification T1–T12 are in architecture.md §7b. | Atomic security state and audit with a local transaction only. Keeps the module boundaries. Alternatives (other persistence, shared-connection DbContexts) are left to later Specifications. |
| DEC-19 | **Shared transactional execution foundation** (owner decision 0a3e2937 on decision request 488b8193; package placement evaluated in design). The new `NEvo.Transactions` package (refs `NEvo.Core` only) receives the transaction abstractions and the boundary runner, moved from `NEvo.Messaging`: propagation, ownership, the join-compatibility check, strict AbortOnly, completion states and exceptions. It adds `ITransactionalExecutor` for direct execution without `IMessageContext`, the execution scope tree and `IExecutionLifecycleObserver`, with transaction, attempt and final-operation notifications. Messaging's transaction middlewares become adapters over the same engine (retry loop included, refined by DEC-20). `EfTransactionProvider` moves to `NEvo.EntityFramework`, and `IEfTransactionCoordinator` stays the only coordinator. NEvo.Iam consumes this: `IIamOperations` is a thin wrapper, and IAM's outcome, attempt and attempt-transaction middlewares and its `AsyncLocal` collector are removed in favour of a lifecycle observer. A framework Task with Messaging regression and direct-equivalence tests (F1–F10, architecture §2b) precedes `iam-persistence-boundary`. | One implementation of transaction semantics for Messaging and direct application code. Direct execution needs no Messaging. Consumers stop rebuilding framework execution state. |
| DEC-20 | **Developer experience of transactional execution** (design-review 15). Direct execution follows the Messaging experience: **one policy model** (`TransactionPolicy`, the moved `ResolvedTransactionPolicy`, which `[Transactional]` also produces), **one set of defaults** (`TransactionalOptions`, to which Messaging's shared defaults forward), convention defaults (`Required`, like commands), explicit overrides only when needed, and Either-returning work that composes like a handler. **One ambient transaction** for both paths, so a direct call in a handler and a command dispatched inside direct execution each join the outer transaction. The retry loop is the reusable part of the Messaging retry, so it moves into the engine and both paths share `RetryMode` semantics; per-attempt message context and inbox handling stay in Messaging. Work that needs a fresh scope (isolation or retry) takes its dependencies from the engine's scope (`TService` overload); closure rules are refined by DEC-21. Coordination, attempts, the scope tree and lifecycle notifications are internal or library extension points. No AOP. Usage examples are in architecture §2b. | Consistent, low-boilerplate application code; the two paths work together as one unit of work instead of side by side. |
| DEC-21 | **Consumer API refinement** (design-review 16; the approved model, engine, policy model and authorization guarantees are unchanged). (1) **Two direct execution models.** The closure is a single-attempt block in the caller's scope: `Required`/`Supports` only, never retried, and the global `DefaultRetryMode` applies only to re-executable units; an explicit `RequiresNew`, `Suppress` or `RetryMode.Enabled` throws `ArgumentException` at the call, and a join from another DI scope is `Left(TransactionGuaranteeException)`. The service-resolved form is the handler-like unit for isolation and retry. Changing global defaults never makes a closure fail. (2) **Handle-free common path:** `PermissionRequest.Query` (a synchronous recipe bound to the current frame) and `IsAllowedAsync`, plus typed shaping operators (`Where`, `OrderBy`/`ThenBy`, `Skip`, `Take`, `Distinct`, `Select`, `GroupBy`, `SelectMany`; EF `AsNoTracking`/`Include`), each implemented as a validated `Then` step. Rejected operators have no method, and no `IQueryable` is exposed. `PermissionAccess` stays for early failure, grant inspection and frame pinning. (3) **Monadic consistency:** single results are `Either<Exception, Option<T>>` (`FirstOrNoneAsync`, `SingleOrNoneAsync`; `Min`/`Max`/`Average` return `Option`), the existing NEvo repository-read shape, with a `Task` overload of `NEvo.Core`'s `RequireSome`. Absence (`Right(None)`), denial (`Left(PermissionDenied/IdentityUnavailable)`) and infrastructure failure stay distinct, for value types too. (4) **Audiences:** extension points move to `NEvo.Authorization.Extensibility` and `NEvo.Transactions.Extensibility`. (5) **Compiled examples** covering every consumer scenario (api-draft), kept compiling as a samples project (F11). | The common path is concise, type-safe and consistent with NEvo conventions. There are no configuration-dependent runtime surprises, and infrastructure stays out of application code. |
| DEC-22 | **Audit as reusable packages** (owner return of 2026-12-22 on note 18d04d42, option b). The generic IAM audit mechanism moves into three new packages: `NEvo.Audit` (refs `NEvo.Transactions`, `NEvo.Authorization`), `NEvo.Audit.EntityFramework` and `NEvo.Messaging.Audit`. It covers audited operations, an audit log per transactional store, atomic success events, completeness, automatic entity change events, failure records after the final outcome (rules 1–8, `OutcomeUnknown` reconciliation), redaction, health and the counter. Developers use `[Audited]`/`AuditAllCommands`, `IAuditedExecutor` (the same overloads and closure rules as `ITransactionalExecutor`), `IAuditLog.Record`, `RecordChangesOf<T>` and `AuditRecords()`. NEvo.Iam becomes the first consumer and keeps only IAM rules. Three foundation refinements are implemented: the outcome-tree helpers (`IsReplacedAttempt`, `IsReplacedWork`; note 105e6841) and `ExecutionScopeEntries<T>` (note 669c8605) in `NEvo.Transactions`, and coordinator commit ownership for every enlisted context in `NEvo.EntityFramework` (note 118ca8b8). Design in the separate document `audit.md`, which wins over the IAM wording of architecture §7b and the NEvo.Iam API on any difference. | Any part of a system can audit with a few lines, the IAM guarantees become reusable, and NEvo.Iam shrinks to its domain rules. |

Approvals implied by these decisions, each recorded here as given by the owner:
- `NEvo.Authorization.EntityFramework` references the provider-neutral
  `Microsoft.EntityFrameworkCore.Relational`. `NEvo.EntityFramework` and
  `NEvo.Messaging.EntityFramework` already reference it;
- new project `NEvo.Transactions` (DEC-19), with `NEvo.Messaging` and `NEvo.EntityFramework` referencing it, and
  `EfTransactionProvider` moving from `NEvo.Messaging.EntityFramework` to `NEvo.EntityFramework`;
- new projects `NEvo.Iam`, `NEvo.Iam.Web`, `NEvo.Iam.Identity` and `NEvo.Authorization.EntityFramework`, with the references
  listed in architecture.md;
- `OpenIddict.*` and `Microsoft.AspNetCore.Identity.EntityFrameworkCore` move into `src`;
- a message-processing behaviour change in `NEvo.Messaging` (reserved-header stripping,
  the inbound header policy hook, and REST egress using context headers);
- a public API rewrite of the authorization packages.

## Accepted trade-offs & deferred decisions

Accepted trade-offs:
- **No on-behalf-of across processes.** Downstream services authorize with the calling
  service's own grants (D1). The originating user is not authoritative downstream.
- **Revocation lag.** A revoked grant stays effective for up to one message processing,
  bounded by `AccessSnapshotMaxAge`.
- **Additive-only grants.** Exceptions must be modelled by narrower grants, not by deny.
- **Collection filtering uses value lists** (`IN`). Very large scope sets may be slow
  (mitigation at level 4).
- **Point-only conditions make `Query`/`IsAllowedAsync` unavailable** for that permission. It fails
  explicitly.
- **No cross-context atomicity between IAM and business data.** The IAM store is a separate
  `IamDbContext`.

Deferred to later Specifications (designed in architecture.md, not built):
- the standalone IAM host and remote access provider with cache;
- the effective-access wire contract v1 (the draft schema is in architecture.md);
- D3 signed delegation;
- tenant context and isolation filters;
- federation and provisioning (JIT, invitations, group mapping, SCIM);
- grant parameters (for example an approval limit carried in a grant);
- explicit deny, composite roles and scope hierarchy;
- a management UI;
- manifest export/import and a CLI;
- multi-issuer subject identity.

Deferred to the owner: a repository-wide dependency refresh for packages outside this
Specification's projects (for example the Swashbuckle mix 6.6.2/10.3.1 and OpenTelemetry
1.8.x).

## Consequences

- Every consumer of the current authorization API breaks, which is intended. This affects:
  - ExampleApp ServiceA, Documents and Identity.Api;
  - `tests/NEvo.Messaging.Authorization.Tests`, `tests/NEvo.Web.Authorization.Tests`, and
    the authorization-related tests in `tests/NEvo.Ddd.EventSourcing.Tests`.
- `ICurrentUser<TId,TUser>` is replaced by `ICurrentIdentity`. Event-sourcing
  decision-method injection keeps working through DI, unchanged in `NEvo.Ddd.EventSourcing`.
- `NEvo.Messaging` gains reserved-header semantics that apply even to applications without
  authorization. Any custom header starting with `nevo-auth-` is
  dropped. The old `user-context` header gets no special treatment.
- `RestExternalMessageDispatchStrategy` sends the dispatching context's headers (minus
  reserved ones) instead of `IMessageContextProvider.CreateHeaders()`. This gives egress
  parity with the outbox (R8).
- Every `NEvo.Messaging.Web` endpoint, including `/dispatch`, maps `UnauthorizedAccessException`
  to 403 and the new `NEvo.Messaging.ResourceNotFoundException` to 404 (architecture.md §6).
  Only an *intentional* application not-found result gives 404, where an absent row and an
  inaccessible row look alike (N6). `KeyNotFoundException` and other errors keep the
  existing 500.
- New external dependencies in `src`: OpenIddict (latest) and ASP.NET Core Identity EF.
  Only `NEvo.Iam.Identity` takes them.
- An ADR records DEC-01, DEC-03 and DEC-08 in `docs/decisions/`.
