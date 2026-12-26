# Architecture

This document covers the approved model only (decisions.md DEC-01…DEC-35). Code identifiers
are fixed in `api-draft.md`. This document defines structure, flow, invariants and
semantics.

## Chosen structure

**Grant-centric access snapshot (M2).** The logical layers, from the edge inwards:

```
Edge (HTTP request / message ingress / background job)
  1. Establish trusted identity        ExecutionIdentity = Actor (+ optional Subject)
                                        sources: HTTP principal | message feature (in-process) | explicit job scope
  2. Resolve access (lazy, memoized)   IAccessProvider → AccessSnapshot (normalized grants)
  3. Requirement enforcement           [RequirePermission<T>] on message + handler method (AND)
  4. Resource/collection enforcement   PermissionAccess.Query(…).Then(…).ToListAsync/CountAsync/… / IsAllowedAsync / EnsureAsync (one binding)
```

**Core concepts** (all in `NEvo.Authorization`):

- **Permission definition.** A type implementing `IPermissionDefinition`, whose static
  descriptor holds:
  - `PermissionId`: a stable lowercase dotted string, for example `invoices.read`;
  - a display name and an optional group;
  - its declared **scope dimensions** (`ScopeDimension<T>`, for example
    `company : Guid`).

  The CLR name is irrelevant on the wire.
- **Permission registry.** An in-memory registry of the definitions registered for the
  running application. It is filled by explicit registration or by scanning *explicitly
  named* assemblies, and validated at startup.
- **Grant.** `(PermissionId, constraints: dimension → Values{…} | Unrestricted)`, with
  optional provenance. It is language-neutral (string values).
- **Access snapshot.** The identity, the effective grants (already normalized: no roles,
  no overrides), the resolution time and the provider revision.
- **Grant normalizer.** A pure function that implements DEC-03/04/05. Inputs are roles,
  assignments with scope and narrowing restrictions, and direct grants. Output is a list
  of effective grants plus diagnostics. Local RBAC and `NEvo.Iam` both use it, so both
  have identical semantics.
- **Scope bindings.** A map from `(resource or message CLR type, dimension)` to a member
  expression `T → value`. Optionally they add per-permission **conditions**, which come in
  three kinds:
  1. scope membership, generated from the bindings;
  2. expressible conditions: `Expression<Func<T, ConditionContext, bool>>`, where the
     context values are inlined as constants before composition;
  3. point-only conditions: async and non-translatable. `Query`/`IsAllowedAsync` throw for such
     permissions.
- **Permission access.** The per-permission view of the snapshot. It builds one predicate
  per `(permission, T)`:

  ```
  OR over effective grants g of p:
      AND over declared dimensions d of p:
          g[d] = Unrestricted → true
          g[d] = Values(V)    → V.Contains(binding(T,d)(x))
      AND conditions of kind 2 for (p, T)
  no grants → false
  ```

  `AuthorizedQuery` terminals apply this as `IQueryable.Where` at execution (§3b). `IsAllowedAsync` evaluates
  the compiled form, cached on the snapshot per `(p, T)`. `EnsureAsync` evaluates it plus
  any kind-3 conditions. Every operation first obtains a fresh snapshot (§3b).

**IAM (levels 1–3 built, 4–6 designed).** IAM is a set of NEvo-built modules, composed into
the host:

| Logical module | Package | Responsibility |
|---|---|---|
| Permission catalog | `NEvo.Iam` | Durable view of registry definitions per source (application/module). Synchronized in-process at startup. |
| Role management | `NEvo.Iam` | System roles, templated roles (G2) and administrator roles. Template proposals. |
| Access management | `NEvo.Iam` | Assignments (subject → role, scope, narrowing restrictions), direct grants, validation against the catalog. |
| Local access provider | `NEvo.Iam` | `IAccessProvider` with `Grants \| SubjectResolution`, using the shared normalizer. |
| Effective access | `NEvo.Iam` (internal) | The one computation of effective grants for stored and candidate access, shared by the provider, inspection and anti-escalation (§7c). |
| Role revision | `NEvo.Iam` (internal) | The concurrency boundary of a role's permissions and assignments: every operation that changes either reads and advances it (§7d). |
| System-role upgrade | `NEvo.Iam` (internal) | Applies a new definition of `iam-administrator` at startup, only when the host configuration approves that exact version (§7e). |
| Audit | `NEvo.Iam` | An append-only security audit (§7a): every access, role, catalog and bootstrap change in the same transaction, failed security operations through a separate writer. Not optional. |
| Bootstrap | `NEvo.Iam` | Assigns the first administrator to a configured subject once. No credentials are created. |
| Management API | `NEvo.Iam.Web` | Minimal-API endpoints over IAM CQRS commands and queries. |
| Identity + OAuth/OIDC | `NEvo.Iam.Identity` | ASP.NET Core Identity accounts and an OpenIddict server (authorization code + PKCE, client credentials, refresh). Tokens carry identity and protocol claims only. |

IAM authorizes its own management operations with NEvo authorization through its *local*
provider. Its own permissions are `iam.catalog.read`, `iam.roles.read`,
`iam.roles.manage`, `iam.access.read`, `iam.access.manage` and `iam.audit.read`. They are
unscoped at level 3.

## Package boundaries & dependencies

```
NEvo.Core
 ├─ NEvo.Transactions                  (refs: NEvo.Core; M.E.DependencyInjection/Logging/Options abstractions)   NEW (§2b, DEC-19, DEC-20)
 │    ├─ NEvo.Messaging                (now refs NEvo.Transactions; transaction middlewares become adapters)
 │    └─ NEvo.EntityFramework          (now refs NEvo.Transactions; hosts EfTransactionProvider; AddEntityFrameworkTransactions<T>() registers the engine)
 ├─ NEvo.Authorization                 (refs: NEvo.Core)            BCL incl. System.Security.Claims; no ASP.NET, no EF
 │    ├─ NEvo.Audit                    (refs: NEvo.Transactions, NEvo.Authorization)   NEW (audit.md, DEC-22)
 │    │    ├─ NEvo.Audit.EntityFramework (refs: NEvo.Audit, NEvo.EntityFramework; EF Core Relational)   NEW
 │    │    └─ NEvo.Messaging.Audit      (refs: NEvo.Audit, NEvo.Messaging)   NEW
 │    ├─ NEvo.Messaging.Authorization  (refs: NEvo.Authorization, NEvo.Messaging)
 │    ├─ NEvo.Web.Authorization        (refs: NEvo.Authorization; FrameworkReference Microsoft.AspNetCore.App)
 │    ├─ NEvo.Authorization.EntityFramework (refs: NEvo.Authorization; Microsoft.EntityFrameworkCore.Relational)   NEW (EF executor, §3b)
 │    └─ NEvo.Iam                      (refs: NEvo.Authorization, NEvo.Messaging.Cqrs, NEvo.EntityFramework, NEvo.Audit, NEvo.Audit.EntityFramework, NEvo.Messaging.Audit)   NEW
 │         ├─ NEvo.Iam.Web             (refs: NEvo.Iam, NEvo.Messaging.Web, NEvo.Web.Authorization)           NEW
 │         └─ NEvo.Iam.Identity        (refs: NEvo.Iam, NEvo.Web.Authorization; OpenIddict.AspNetCore,
 │                                      OpenIddict.EntityFrameworkCore, Microsoft.AspNetCore.Identity.EntityFrameworkCore)  NEW
 ├─ NEvo.Messaging                     reserved-header stripping + IInboundHeaderPolicy + ResourceNotFoundException (new, neutral)
 │    ├─ NEvo.Messaging.Web            calls stripping + inbound policy; 403 on /dispatch (no auth reference)
 │    └─ NEvo.Messaging.EntityFramework strips reserved keys on persist and restore (no auth reference); inbox/outbox only,
 │                                      its transaction registration delegates to NEvo.EntityFramework's provider (§2b)
```

Rules checked against `development.package-boundaries`:
- **Downward only.** No package references `NEvo.Iam*` except `NEvo.Iam*` itself.
- **Opt-in.** `NEvo.Authorization` takes no new external package. EF Core enters only
  through `NEvo.Authorization.EntityFramework`, which references
  `Microsoft.EntityFrameworkCore.Relational` for store-column metadata (owner decisions; DEC-10). AC11 holds: ASP.NET
  appears only in `NEvo.Web.Authorization`, `NEvo.Iam.Web` and `NEvo.Iam.Identity`.
- **New edges only to `NEvo.Transactions`.** `NEvo.Messaging` and `NEvo.EntityFramework`
  reference it. Direct transactional execution therefore needs only `NEvo.Transactions`
  plus a provider (for example `NEvo.EntityFramework`), and **never `NEvo.Messaging`**
  (DEC-19).
- **No other new edges among existing packages.** `NEvo.Messaging.Web` and
  `NEvo.Messaging.EntityFramework` do not reference authorization. `NEvo.Web.Authorization`
  does not reference messaging.
- **Composition is done by the application.** `NEvo.Messaging.Authorization` registers its
  `IInboundHeaderPolicy`, and `NEvo.Web.Authorization` registers the HTTP identity source.
- **Package docs and the dependency graph** in `docs/development/package-boundaries.md` are
  updated, with eight new nodes (three audit packages: audit.md §2).

## Runtime flow & invariants

### 1. Identity establishment: authorization frames

An **authorization frame** is the unit of authorization state. Each frame holds:
- one pinned `ExecutionIdentity`, including the in-memory actor claims;
- one `AccessSnapshotMemo` that belongs **only** to that frame.

Frames form an AsyncLocal stack, and **the innermost active frame is the current one**.
There are three ways to open a frame:

| Frame opened by | Package | Lifetime | Trust basis |
|---|---|---|---|
| `IExecutionIdentityScope.Begin(identity)` | Authorization | Until the returned handle is disposed. Disposal restores the previous frame **with its memo intact**. | Trusted code only (jobs, hosted consumers, tests, deliberate "run as system" inside a handler). |
| Message stage 300 (`AuthorizationContextMiddleware`) when no frame matches the current identity (§2) | Messaging.Authorization | The message processing. Stored in `AuthorizationFeature`, which child contexts inherit. | Identity taken from the current frame, or from the HTTP source. **Never from headers.** |
| HTTP request (implicit root frame per DI scope) | Web.Authorization (identity), Authorization (frame) | The request scope | Validated by the host's authentication scheme. The kind is resolved per §1a. |

`ExecutionIdentity`:
- `Actor` is required.
- `Subject` is always `None` in this delivery (D1). The type supports it for D3.
- The actor's `ClaimsPrincipal` is attached *in-memory only*, for claims-based providers.

**Isolation rules:**
- **A memo is never shared between frames.** Changing the actor, the subject or the
  actor claims always means a different frame. Claim-derived provider inputs (for example
  `AssignFromClaim`) therefore cannot leak between identities.
- **Nested scopes.** Suppose frame A resolves, then `Begin(B)` resolves B's own snapshot,
  then B is disposed. A continues with **its original snapshot**: no re-resolution and no
  trace of B's grants. This holds before expiry as well.
- **Messages inherit the frame.** A message dispatched inside `Begin(B)` runs under B,
  even when it reuses the outer context object (§2).
- **Context extensions follow the same rules.** A later trusted execution context (level 5,
  for example tenancy) is pinned in the frame next to the identity (§8a).

### 1a. Principal kinds and subject keys

- **Principal key.** A principal is always the pair `(Kind, Id)`.
  - Its canonical encoding is `user:<id>`, `service:<id>` or `system:<id>`. The kind
    prefix is lowercase. The id is case-sensitive and may contain `:` after the first
    separator.
  - This encoding is used on the wire (IAM commands, queries, configuration), in logs
    and audit, and in the bootstrap setting.
  - IAM persistence stores `SubjectKind` and `SubjectId` in separate columns. The pair
    identifies a principal uniquely (DEC-15). That uniqueness belongs to the principal
    identity, **not** to the collections that refer to it: assignments, direct grants,
    audit entries and bootstrap runs use the pair as a **non-unique** composite lookup
    index, so one subject can have many records in each (§7 "Subjects in IAM").
  - A user and a service with the same id text are **different principals**.
- **HTTP kind resolution** (`HttpIdentityOptions`), first match wins:
  1. If a `principal_kind` claim exists (the claim type is configurable), its value
     (`user` / `service`) selects the kind. The id comes from `sub`, or from `client_id`
     when `sub` is absent.
  2. Otherwise, if `client_id` is present and `sub` is either absent or equal to
     `client_id` (as RFC 9068 issuers emit for client-credentials tokens), the principal
     is `Service(client_id)`.
  3. Otherwise `sub` is present and the principal is `User(sub)`.
  4. Otherwise there is no identity.
- **`NEvo.Iam.Identity` always emits `principal_kind`.** It emits `user` for
  authorization-code and refresh tokens, and `service` for client-credentials tokens
  (where `sub` = `client_id`). Kind resolution for its tokens therefore never relies on
  rule 2.

### 2. Message processing

Pipeline nesting (stage values from `MessageProcessingStage` /
`MessageProcessingHandlerStage`):

```
message chain:  Authorization 300 → TransactionRetry 400 → Transaction 500 → Inbox 600 → strategy
  strategy → per handler:  Authorization 200 → Transaction 300 → Inbox 400 → [Guard 450] → Resilience 500 → handler
```

- Each retry attempt re-runs only stages above 400, in a child context
  (`TransactionRetryMessageProcessingMiddleware.cs:61-67`).
- Internal synchronous dispatch reuses the **same** context object
  (`InternalSyncProcessDispatchStrategy`).
- Parallel event handlers get isolated child contexts.
- The handler inbox returns `Right` for an already-processed handler **without invoking
  `next()`** (`InboxMessageProcessingMiddleware.cs:37-41`).

**Message stage 300: `AuthorizationContextMiddleware` establishes the authorization context
and makes no provider call** (DEC-09).
- If the context has an `AuthorizationFeature` whose frame is the current innermost frame
  (a nested message on the same context, a retry or an in-process child), it is reused.
- If the current innermost frame differs (for example a message dispatched inside
  `Begin(B)` on the outer handler's context), the middleware installs a feature for that
  frame for this processing and **restores the previous feature in `finally`**.
- Otherwise it opens a new frame from the HTTP identity, if any, and stores the feature.
- With no identity, the feature holds `None`.
- **The snapshot memo starts empty.** An authenticated message without permission
  requirements, and whose handlers never call `IAuthorizer`, **never contacts the access
  provider**. Provider availability does not affect it.

**Inbound transport (`/dispatch`).** Before any header copy, core strips reserved keys, and
then `IInboundHeaderPolicy.Admit(strippedKeys, context)` runs:
- With no authorization installed, the default policy admits.
- With authorization installed, the policy returns `Left(DelegationRejectedException)` if
  any `nevo-auth-*` key was present.

**Handler stage 200: `PermissionEnforcementMiddleware`, for each handler invocation and
each attempt.**
1. Push a **new per-invocation tracker** (see below).
2. Collect `[RequirePermission<T>]` from the message type and from
   `HandlerDescription.Method`. Requirements combine as AND.
3. If there are no requirements, call `next()` and **make no provider call**.
4. Otherwise, for each requirement:
   1. Is the identity present? Otherwise `IdentityUnavailableException`.
   2. Get the snapshot from the current frame's memo. **Here the snapshot is resolved
      lazily on first need, and refreshed when it is older than `AccessSnapshotMaxAge`**
      (§3). A failure gives `Left(AccessResolutionException)`.
   3. Does at least one *applicable* grant exist for that `PermissionId`? Otherwise
      `PermissionDeniedException`. This is matching by id (R-D1/AC1).
   4. **Message-level check:**
      - If a binding registration `For<TMessage>()` exists, run `EnsureAsync(message)`
        (all condition kinds, §5). Startup validation guarantees that the registration
        covers every declared dimension.
      - Without a registration for the message type, the check is presence only.
      - A fully performed message check is recorded in the tracker.

**Per-invocation tracking (guard bookkeeping).**
- The tracker is a separate `HandlerAccessTracking` context feature implementing
  `INonInheritableMessageContextFeature`, so child contexts never copy it. It is never
  part of `AuthorizationFeature`.
- Stage 200 pushes a fresh tracker, runs `next()`, and restores the previous one in
  `finally`. This gives a per-invocation stack:
  - sequential siblings, nested same-context messages and retry attempts each get their
    own tracker;
  - parallel handlers have isolated contexts.
- `IAuthorizer` and `PermissionAccess` record `GetAccessAsync`, every `AuthorizedQuery` terminal call,
  `IsAllowedAsync` and `EnsureAsync` usage for a
  permission into the current top tracker through the seam (§2a).

**Scoped-access guard** (opt-in, `EnableScopedAccessGuard`): a handler middleware at order
`MessageProcessingHandlerStage.Inbox + 50` (450). That is **inside** both the handler
transaction (300) and the handler inbox (400), and outside resilience (500).
- **Duplicate delivery:** the inbox short-circuits before the guard, so the guard never
  sees an empty tracker for a handler that was not invoked. A successful duplicate stays
  `Right`.
- **Actual invocation:** after a `Right` from the handler, the guard checks the current
  invocation's tracker. If a required scoped permission was neither message-checked nor
  consulted, it returns `Left(ScopedAccessNotEnforcedException)`.
  - The inbox therefore does not register the handler as processed (`next().BindAsync`).
  - The handler transaction, and a joined message transaction through its owner, rolls
    back.
- With no active transaction, the `Left` still fails the message without rollback. The
  guard is a dev/test tool, documented as such.

**Denial, nesting and retry outcomes** (independent of the provider-call placement
concern in §3a):

| Situation | Outcome |
|---|---|
| Requirement denied at handler stage 200 | `Left(PermissionDeniedException)`. Stage 200 is outside the handler transaction and inbox, but inside the message transaction and inbox when the message boundary opened one (commands default to `Required`). That transaction rolls back, including the message inbox registration. A denial is not transient, so it is not retried (`TransactionRetryMessageProcessingMiddleware.cs:95-106`). |
| Access resolution or refresh fails | `Left(AccessResolutionException)`, with the same rollback as a denial. Not retried by default (an application may opt in through `ShouldRetry`). |
| Denial in a nested, joined message | `Left` propagates. If the outer handler returns it, the shared transaction rolls back. |
| Transient failure → retry | The attempt's child context inherits the feature, so the same frame and memo are used. A snapshot that has expired by then is refreshed on next use. Each attempt gets fresh trackers. |
| Guard violation | Rollback as described above. The handler inbox is not registered. |
| Duplicate handler delivery | The inbox returns `Right`. Neither the guard nor the handler runs. |

### 2a. Foundation execution-state seam (package graph)

`NEvo.Authorization` never references messaging. `IAuthorizer` depends on a
foundation-owned seam:
- `IAuthorizationExecutionState`: the current frame's identity, the frame's
  `AccessSnapshotMemo`, and a `RecordAccessUse(PermissionId)` sink.
- `IAuthorizationExecutionStateProvider.Current`: returns the state for the **innermost
  frame**.

| Implementation | Package | Behaviour |
|---|---|---|
| `FrameExecutionStateProvider` (default, `TryAddScoped`) | Authorization | Uses the AsyncLocal frame stack (`IExecutionIdentityScope`). If no frame is active, it creates the DI-scope root frame from the identity sources (HTTP). Recording is a no-op. |
| `MessageExecutionStateProvider` (replaces the default) | Messaging.Authorization | Same frame stack. In addition it adds the top `HandlerAccessTracking` of the current message context (through `IMessageContextAccessor`) as the recording sink. Without a message context it behaves like the default. |

### 2b. Transactional execution foundation (owner decision 0a3e2937 on 488b8193, DEC-19)

**Goal.** Messaging and direct application code (application services, interactive flows,
hosted operations) use **one** implementation of transaction-boundary mechanics, through
**one** policy model, **one** set of defaults and **one** ambient transaction. Direct
execution needs no `IMessageContext`, no message dispatch and no `NEvo.Messaging`
reference. The two paths are **not side by side**: they nest into each other in both
directions and behave as one unit of work. There is no second coordinator, no copy of the
semantics, no AOP and no separate policy model.

**Developer experience (design-review 15).** The direct API follows the Messaging
experience:
- **Convention over configuration.** Messaging needs nothing on a command handler,
  because commands default to `Required`. A direct `ExecuteAsync(work)` likewise needs no
  policy, because it defaults to `Required`. Store, isolation and retry defaults come from
  the **same** options.
- **Explicit overrides only when needed.** `[Transactional(...)]` on a handler or message,
  or a `TransactionPolicy` argument on a direct call. The attribute and the argument are
  the **same policy** (`TransactionalAttribute.ToPolicy()`).
- **Monadic.** The work returns `Task<Either<Exception, T>>`, exactly like a handler.
  `Right` commits (after the checkpoint flush) and `Left` rolls back. Results compose with
  `MapAsync` and `BindAsync`.
- **Infrastructure stays infrastructure.** Application code sees `ITransactionalExecutor`,
  `TransactionPolicy` and the options. Coordination, the ambient holder, attempts, the
  execution scope tree and lifecycle notifications are internal, or are extension points
  for libraries (NEvo.Iam), never mandatory concerns.

**What exists today, and is reused rather than reimplemented:**

| Piece (today) | Where | Fate |
|---|---|---|
| `IEfTransactionCoordinator` (begin, enlist, checkpoint, commit or rollback, `CommitOutcomeUncertain`, execution strategy) | `NEvo.EntityFramework` | **Unchanged.** It stays the only coordinator. |
| `ITransactionProvider`, `ITransactionBoundary`, `ITransactionContext`, `TransactionOptions`, `TransactionPropagation`, `TransactionCompletionState`, `TransactionRetryMode`, and the `TransactionConfiguration`/`Guarantee`/`Aborted`/`CommitOutcomeUncertain` exceptions | `NEvo.Messaging.Transactions` | **Moved** to `NEvo.Transactions` (namespace `NEvo.Transactions`), with the same members. |
| `ResolvedTransactionPolicy(Propagation, IsolationLevel?, StoreKey?, RetryMode)` | `NEvo.Messaging` | **Moved and renamed** to `TransactionPolicy`, with the same four members and semantics. It is **the** policy model for both paths. `IMessageTransactionPolicyContributor` returns it, and `TransactionalAttribute.ToPolicy()` produces it. |
| Shared defaults on `TransactionalMessagingOptions` (`DefaultIsolationLevel`, `DefaultStoreKey`, `DefaultRetryMode`, `Retry`) and `TransactionRetryOptions` | `NEvo.Messaging` | **Moved** to `TransactionalOptions` in `NEvo.Transactions`. `TransactionalMessagingOptions` keeps its message-specific defaults and rules (`DefaultMessagePropagation`, the event propagations, `ForMessage`, `ForHandler`). Its four shared properties **forward** to the single `TransactionalOptions` instance, so both paths read one source. |
| `TransactionBoundaryRunner` (`RunInNewTransactionAsync`, `JoinAsync`, strict AbortOnly `Complete`) and the propagation dispatch of the message and handler middlewares (join, open, isolate, run without; join-compatibility check) | internal, `NEvo.Messaging`, bound to `IMessageContext` | **Moved** into `NEvo.Transactions` as one internal **transaction engine**, parameterized by an *execution host* (how to open an isolated scope or a fresh attempt scope) instead of `IMessageContext`. Inbox-ordering validation stays in Messaging. |
| The retry loop of `TransactionRetryMessageProcessingMiddleware` (attempts, backoff, `ITransactionProvider.IsTransientFailure`, retry only after `RolledBack`, only for the transaction owner) | `NEvo.Messaging` | **Moved** into the engine. It is the reusable part: it depends only on the policy, the provider and the options. Both paths therefore get the same `RetryMode` semantics. The message-specific part, a child message context and DI scope per attempt and the inbox interplay, stays in Messaging as its execution host. |
| `EfMessagingTransactionProvider` and `EfTransactionExceptionMapper` | `NEvo.Messaging.EntityFramework` | **Moved** to `NEvo.EntityFramework` as `EfTransactionProvider`. `AddEntityFrameworkTransactions<TDbContext>()` (already existing) now also registers the provider and the executor. `AddEntityFrameworkMessageTransactions<T>()` stays as a forwarding call. |
| `TransactionalAttribute`, `TransactionPolicyResolver`, `TransactionalMessagingOptions`, `IsolatedHandlerException`, `DuplicateMessageProcessingException`, the inbox | `NEvo.Messaging` | **Stay** (message-processing concerns). The middlewares become thin adapters: they resolve the policy as today and call the engine. |

**Package placement (evaluated):**
- **New `NEvo.Transactions`** (chosen). It refs `NEvo.Core` and the DI, logging and
  options abstractions only. Both Messaging and EF depend on it, and direct users need
  nothing from Messaging.
- **`NEvo.Core`** (rejected). Core holds pipeline primitives with no DI dependency.
- **`NEvo.EntityFramework`** (rejected). Messaging must work without EF
  (`development.transaction-model`), and the abstractions are provider-neutral.
- **`NEvo.Messaging`** (rejected). Direct execution must not require Messaging.

**One ambient transaction, one unit of work.**
- The engine keeps the **current execution** in one internal `AsyncLocal`, the execution
  scope tree described below. The active transaction is that of the nearest scope,
  stopping at an isolation boundary. **That is the only holder.** Messaging's
  `context.GetTransactionContext()` and the injectable `ITransactionContext` are views of
  it. The internal per-message `TransactionExecutionContext` feature is removed.
- So composition works **in both directions, in the same DI scope**:
  - a direct `ExecuteAsync` inside a handler **joins** the message's transaction;
  - a command dispatched in-process inside a direct `ExecuteAsync` reaches message stage
    500 with an active transaction, and **joins** it by the usual command rule
    (`Required`).
  In either case the inner work's `Left` marks the shared transaction rollback-only, and
  only the outermost owner commits (strict AbortOnly).
- **Isolation** (`RequiresNew`, or `Suppress` while a transaction is active) and **retry
  attempts** need a fresh DI scope, because the EF coordinator holds one transaction per
  DI scope:
  - the Messaging host keeps today's behaviour (a child message context plus a DI scope);
  - the direct host creates a DI scope, and the work's dependencies come from it (the
    `TService` overload below), exactly as a handler is resolved from its scope.

**Public direct API: two execution models, compared (design-review 16, DEC-21).**
```csharp
Task<Either<Exception, T>> ExecuteAsync<T>(Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken ct = default);
Task<Either<Exception, T>> ExecuteAsync<T>(TransactionPolicy policy, Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken ct = default);
Task<Either<Exception, T>> ExecuteAsync<TService, T>(Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken ct = default);
Task<Either<Exception, T>> ExecuteAsync<TService, T>(TransactionPolicy policy, Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken ct = default);
```

| | **Closure**: `ExecuteAsync(work)` | **Service-resolved**: `ExecuteAsync<TService, T>(work)` |
|---|---|---|
| What it is | A transactional block in the caller's DI scope | A unit of work, like a handler: the engine resolves `TService` |
| Dependency scope | The caller's. Dependencies are captured (`db`, services) | The scope the engine chose: the transaction owner's scope when it joins or opens in place; an isolated scope for `RequiresNew`/`Suppress` under an active transaction; a fresh scope for each retry attempt |
| Retry | **Never retried.** Re-running a closure would reuse a `DbContext` whose change tracker still holds the failed attempt, and would repeat the side effects of captured services. The global `DefaultRetryMode` **does not apply** to closures: it applies to re-executable units only | Retried per the explicit policy or the global default. Each attempt gets a fresh scope and fresh dependencies, exactly the Messaging handler model |
| Propagation | `Required` (default) and `Supports` only. Captured dependencies cannot be isolated | All four |
| Failure modes | **Deterministic and local.** An explicit policy with `RequiresNew`, `Suppress` or `RetryMode.Enabled` throws `ArgumentException` at the call, in every context (programmer error, found by the first test). **Changing global defaults never makes a closure fail** | Only the shared engine semantics below |
| Ergonomics | The shortest form, and the natural one inside application services | One type argument. It fits work that is already a service, or that must survive the caller's rollback or be retried |

- **Choice rule (documented):** write a closure for "do this atomically here". Use the
  service-resolved form when the work needs its own transaction or retries.
- **A closure joins only a transaction owned in the same DI scope.** The EF coordinator
  holds one transaction per scope, so a captured `DbContext` from another scope would not
  be enlisted. Joining from another scope returns `Left(TransactionGuaranteeException)`.
  The service-resolved form resolves `TService` from the owner's scope and therefore
  joins correctly.
- **Alternatives rejected:**
  - rejecting closures when retry is enabled globally (attempt 16): a change to global
    configuration would break unchanged callers;
  - retrying closures in the same scope, as the EF execution strategy does: a stale change
    tracker and duplicated side effects are an unsafe default;
  - the service-resolved form only: boilerplate for the most common case;
  - a closure receiving an `IServiceProvider`: not type-safe, since captured dependencies
    still compile and silently misbehave.
- **Messaging is unchanged:** a handler is a re-executable, service-resolved unit, so retry
  and isolation keep working exactly as today.

**Semantics (shared engine, identical for both paths):**
- **Without a policy:** `TransactionPolicy.Required`, with store and isolation (and, for
  re-executable units, retry) from `TransactionalOptions`. This is the same as an
  undecorated command.
- `Required` or `Supports` with an active transaction **joins**, and a `Left` marks it
  rollback-only.
- `Required` without one, and every `RequiresNew`, **opens** a transaction. Only the opener
  completes it. **Strict AbortOnly:** a `Right` on a rollback-only transaction becomes
  `TransactionAbortedException`.
- `Supports` without a transaction, and `Suppress`, run without one. `Suppress` runs
  isolated while a transaction is active.
- A store or isolation mismatch on join is `TransactionGuaranteeException`. A missing
  provider is `TransactionConfigurationException`.
- Retry applies only to an **owned** transaction of a re-executable unit: up to
  `Retry.MaxRetryAttempts`, and only after `RolledBack` with a transient failure. It never
  applies to a joined call.
- Cancellation before `COMMIT` rolls back (`RolledBack`). Cancellation during `COMMIT` is
  `CommitOutcomeUncertain` (`TransactionCommitOutcomeUncertainException`).
- An exception thrown by the work is returned as `Left`, as in a handler.

**Registration: one engine for both paths.**
- `AddTransactionalExecution(Action<TransactionalOptions>?)` registers the engine, the
  executor, `ITransactionContext` and the defaults. It is idempotent: a repeated call only
  configures the same instance, like `AddTransactionalMessaging`.
- `AddEntityFrameworkTransactions<TDbContext>(storeKey?)` registers the coordinator, the
  provider and the engine (by calling `AddTransactionalExecution()`).
- `AddTransactionalMessaging(...)` calls `AddTransactionalExecution()` and installs the
  adapters. It does not create a second engine or a second set of defaults.

**Usage examples.** The compiled consumer examples are in api-draft, "Consumer usage
examples":
- §5: direct execution (closure, service-resolved `RequiresNew`, retried unit);
- §6: nesting in both directions;
- §7: registration.

They are compiled against this draft's signatures. The framework Task turns them into a
documentation-samples project (see "Documentation & verification impact").

**Execution lifecycle: an internal model with extension points for libraries.** The engine
maintains the **execution scope tree** (`AsyncLocal`, flowing through awaits, `Task`s and
child contexts). Application code never touches it. Libraries read it through
`IExecutionScopeAccessor.Current`, and attach per-scope data in `IExecutionScope.Items`.

| Scope kind | Created by | Carries |
|---|---|---|
| `Operation` | every `ITransactionalExecutor.ExecuteAsync`; every Messaging boundary decision (message stage 500, and event-handler stage 300); one per **message chain** at the retry stage (400) | name; parent; `OwnedTransaction` (opened here) or `ActiveTransaction` (joined); an isolation flag; the `Items` bag |
| `Attempt` | the engine's retry loop, once per attempt of an owned transaction (both paths). Without retry, there is one attempt | `AttemptNumber`; `BoundaryTransaction` (the transaction opened directly inside the attempt, which a retry re-executes) |

The **root** is the outermost scope: the outermost message chain, or a direct
`ExecuteAsync` with no current scope. Nested calls in either direction are never roots.

`IExecutionLifecycleObserver` (registered in DI, invoked sequentially, all methods
optional) gets three distinct notifications from the engine:
1. **`OnTransactionCompletedAsync(TransactionCompleted)`.** Fired once per **owned**
   transaction, after the provider returns. It carries `TransactionId`, `StoreKey`, the
   final `State` and the error.
2. **`OnAttemptCompletedAsync(AttemptCompleted)`.** Fired once per attempt. It carries the
   attempt result, the `BoundaryTransaction` state and **`WillRetry`**.
3. **`OnOperationCompletedAsync(OperationCompleted)`.** Fired **exactly once per root**,
   after all retries and after every transaction under it has completed. It carries the
   root result and an immutable **`ExecutionOutcomeTree`**: every scope with its kind,
   parent, owned or boundary transaction id and final state, and result.
   **`IsSuperseded`** is true for an attempt followed by a later attempt of the same
   `Operation`, and for every scope beneath it.

Observer exceptions are caught and logged, and **never change the result**. Observers run
after the root's transactions have finished, and receive `CancellationToken.None`. There is
**no public attempt API**: attempts are created only by the engine.

**Messaging after the change (semantics preserved).**
- Message stage 500 and event-handler stage 300 resolve the policy as today, then call the
  engine through the Messaging host.
- Stage 400 opens the chain's `Operation` scope and hands the retry loop to the engine. It
  keeps the per-attempt child context and DI scope through the host.
- Nested execution, ownership, propagation, the parallel restrictions, `IsolatedHandler`
  failures, inbox ordering and the retry rules **do not change**. Only the namespaces of
  the moved types and the `ResolvedTransactionPolicy` → `TransactionPolicy` name change
  (DEC-12 allows breaking changes).

**Verification (framework Task).**

| # | Test | Expected |
|---|---|---|
| F1 | The existing Messaging transaction, retry, inbox and outbox test suites | Pass unchanged, except for namespace and type-name updates |
| F2 | **Equivalence matrix**, direct `ITransactionalExecutor` vs Messaging: each propagation × {no active, active transaction} × retry {disabled, enabled} | The same open, join, isolate or run-without decision, the same attempts and the same holder visibility (an isolated scope sees no parent) |
| F3 | Ownership and nesting, both paths: a joined work that returns `Left`; a joined work that returns `Right` after a sibling marked rollback-only | Only the owner commits. A joined `Left` marks rollback-only. **Strict AbortOnly:** the owner's `Right` becomes `TransactionAbortedException`, and the transaction is `RolledBack` |
| F4 | **Composition in both directions:** (a) a direct `ExecuteAsync` inside a command handler; (b) a command dispatched in-process inside a direct `ExecuteAsync`; (c) as (b), with the inner handler returning `Left` | (a) and (b) use **one** transaction, owned by the outer side, and only it commits. (c) The outer `Right` becomes `TransactionAbortedException`, and nothing is committed |
| F5 | Rollback and cancellation, both paths: a fault before commit; cancellation before `COMMIT`; cancellation or fault during `COMMIT` | `RolledBack`, `RolledBack`, `CommitOutcomeUncertain` (`TransactionCommitOutcomeUncertainException`) |
| F6 | Join mismatch (store or isolation); a missing provider; the closure overload with an explicit `RequiresNew`, `Suppress` or `RetryMode.Enabled` policy, with and without an active transaction; the closure overload with the global `DefaultRetryMode = Enabled` and a transient failure; a closure joining a transaction owned by another DI scope | `TransactionGuaranteeException`; `TransactionConfigurationException`; `ArgumentException` at the call in every context, before any work; **one** attempt, `Left` with the transient error and no exception about configuration; `Left(TransactionGuaranteeException)`. The service-resolved form with the same global default retries in fresh scopes |
| F7 | Defaults and policy: `TransactionalOptions` defaults apply to both paths; `[Transactional(...)]` and an equal `TransactionPolicy` argument behave identically | The same store, isolation and retry for both paths |
| F8 | Lifecycle observation: a message with retry (a transient fault in attempt 1, a commit in attempt 2); the same as a direct call; a `RequiresNew` child inside attempt 1; a parallel event; a direct root | One `TransactionCompleted` per owned transaction. `AttemptCompleted` ×2, with `WillRetry` true and then false, on **both** paths. **Exactly one** `OperationCompleted` per root, after every commit or rollback. Attempt 1 and its subtree are `IsSuperseded`. The `RequiresNew` child's own state is reported. A nested call produces no root event. An observer that throws changes nothing |
| F9 | Package independence: a test project that references only `NEvo.Transactions` and `NEvo.EntityFramework` (SQLite) | Direct execution, including retry, works with no `NEvo.Messaging` assembly loaded (asserted) |
| F11 | Compiled samples: the api-draft consumer examples, §1–§7, in a documentation-samples project against the real packages | Build succeeds with warnings as errors; §5–§6 also run on SQLite and assert one transaction in both nesting directions |
| F10 | No second coordinator and no second engine | A reference check shows that only `EfTransactionCoordinator` begins or commits EF transactions, and that both paths call the single engine |

### 3. Snapshot lifetime (L1, DEC-09: owner-approved semantics)

- **Lazy.** A frame's memo resolves the snapshot only when a permission-based
  authorization operation needs it:
  - stage 200 with requirements;
  - `IAuthorizer.GetAccessAsync`, `Ensure*`, or the HTTP policy adapter.

  Establishing an identity never calls the provider.
- **Refresh on expiry.** When an operation needs the snapshot and
  `now − ResolvedAt > AccessSnapshotMaxAge` (default 5 minutes), the memo **refreshes**,
  and the operation is evaluated with the refreshed data. Expiry alone never fails an
  operation. If the refresh fails or is cancelled, the operation fails closed with
  `Left(AccessResolutionException)` or `OperationCanceledException`. The expired grants
  are **never** used.
- **Shared within a frame.** Retries, in-process children and nested messages on the same
  frame share the memo, because the feature is inherited (`MessageContext.cs:33-38`).
  Concurrent readers (parallel handlers) share one in-flight resolution.
- **Not memoized:** failures and cancellations. An inbox redelivery is a new processing,
  so it opens a new frame unless an enclosing frame exists.
- **Derived objects are cached per snapshot.** The composed predicate (grant values and
  actor constants embedded) and its compiled delegate are cached **on** the
  `AccessSnapshot` instance per `(p, T)`. Only grant-independent parts (binding selector
  expressions, condition templates) are cached globally. A refresh produces a new snapshot
  and therefore new derived objects.

### 3b. Freshness boundary for handles, point checks and deferred queries

The rule: **every authorization operation is evaluated against a snapshot that is fresh at
the start of that operation.** "Fresh" means `now − ResolvedAt ≤ AccessSnapshotMaxAge`,
measured with the injected `TimeProvider`.

- **A `PermissionAccess` is a handle bound to `(frame, permission)`, not to a snapshot.**
  - Each operation on the handle obtains the frame's current snapshot through
    `AccessSnapshotMemo.GetOrResolveAsync(maxAge)`. If the snapshot is expired, it is
    refreshed (DEC-09).
  - The operation then evaluates the returned snapshot's derived predicate.
  - A retained handle therefore can never evaluate expired grants. A second check on the
    same handle after expiry (for example the destination `EnsureAsync` in `MoveInvoice`)
    triggers a refresh and sees a revocation.
  - If the refresh fails or is cancelled, that operation returns `Left` (fail closed),
    regardless of earlier successes on the handle or of a refresh attempted elsewhere in
    the frame.
- **All operations are asynchronous.** There is **no synchronous point check**, because a
  sync call could not refresh an expired snapshot. `IsAllowed` and `IsGranted` exist only
  as `IsAllowedAsync` and `IsGrantedAsync`.
- **Common path without a handle (design-review 16, DEC-21).** Query recipes are
  grant-free and every terminal authorizes itself, so acquiring a handle first adds
  nothing for ordinary reads and writes:
  ```csharp
  authorizer.For<ReadInvoices>().Query(db.Invoices)
      .Where(i => i.Status != InvoiceStatus.Draft)
      .OrderBy(i => i.Number).Skip(20).Take(10)
      .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
      .ToListAsync(ct);
  ```
  - **`PermissionRequest.Query(source)`** is synchronous and does no I/O. It returns the
    same `AuthorizedQuery<T>` as `PermissionAccess.Query`, with the same configuration
    checks. The recipe is **bound to the frame that is current when `Query` is called**,
    exactly as a handle is. If no identity is established, the recipe is still created,
    and each terminal returns `Left(IdentityUnavailableException)`. Every terminal runs
    the unchanged four steps below: frame check, fresh snapshot, `Where(P)` first, executor.
  - `PermissionRequest` also gains **`IsAllowedAsync(resource)`**, next to `EnsureAsync`
    and `EnsureGrantedAsync`. Each operation on a request uses the current frame and a
    fresh snapshot.
  - **Typed shaping operators** on `AuthorizedQuery<T>`: `Where`, `OrderBy` and
    `OrderByDescending` (returning `AuthorizedOrderedQuery<T>`, with `ThenBy` and
    `ThenByDescending`), `Skip`, `Take`, `Distinct`, `Select`, `GroupBy` and `SelectMany`
    (navigation). EF adds `AsNoTracking()` and `Include(...)` as extensions in
    `NEvo.Authorization.EntityFramework`.
    - Each operator **is** a `Then` step. It is built as the same quoted expression,
      validated by the same allowlist (rules 1–5 below), and sets the same mutation-safe
      flag (`Where` keeps it; every other operator clears it). They are typed wrappers,
      not a second mechanism.
    - Only membership-preserving operators get a method. The rejected operators
      (`Concat`, `Join`, …) have none, so the common path cannot even express them.
    - `Then(shape)` stays for the remaining allowlisted operators (`SkipWhile`,
      `TakeWhile`, `TakeLast`, `DistinctBy`, `ThenInclude`, …).
    - The recipe still exposes no `IQueryable`, enumerable or enumerator. There is no
      `AsQueryable()` and no LINQ provider. Query syntax (`from i in recipe where …
      select …`) works because the method names match.
  - **`PermissionAccess` (the handle) stays for what it adds:**
    - an operation that fails early, on identity or resolution, before any work
      (`GetAccessAsync`);
    - grant inspection (`IsGrantedAsync`, `GetGrantsAsync`) and the guaranteed `Identity`;
    - pinning several operations to one frame explicitly: using the handle under another
      frame throws, whereas a `PermissionRequest` follows the current frame.
- **Single results are `Option`, never a nullable default (monadic consistency).**
  - `FirstOrNoneAsync` and `SingleOrNoneAsync` return `Either<Exception, Option<T>>`.
    These replace `FirstOrDefaultAsync` and `SingleOrDefaultAsync`, whose `T?` cannot
    express absence for an unconstrained value type (`T? == T`, so `0` and "no row" look
    the same).
  - `MinAsync` and `MaxAsync` return `Option<TValue>`, and `AverageAsync` returns
    `Option<double>`, or `Option<decimal>` for `decimal` selectors.
  - `SumAsync` keeps `TValue`, because the sum of nothing is 0, as in LINQ.
  - A projected `null` element (`Select(i => i.Note)`) becomes `None`. Project into a
    record to tell a null value apart from no row.
  - **Three outcomes stay distinct:**

    | Outcome | Value |
    |---|---|
    | Absent, or not visible to this caller (no existence leak) | `Right(None)` |
    | Authorization denial | `Left(PermissionDeniedException)` from `Ensure*`, `[RequirePermission]` or a destination check; `Left(IdentityUnavailableException)` |
    | Infrastructure failure | `Left(AccessResolutionException)`, `Left(OperationCanceledException)`, or a provider or database error |

  - This is the existing NEvo repository-read shape (`Option` inside `Either`, as in
    `IAggregateRepository.LoadAggregateAsync`). `NEvo.Core.EitherAsyncExtensions.RequireSome`
    gains an overload for `Task<Either<L, Option<R>>>`, so "load or 404" is
    `.SingleOrNoneAsync(ct).RequireSome(() => new InvoiceNotFoundException(id))`. No new
    abstraction is introduced.
- **Collections: framework-owned execution; the authorized query never reaches user code.**
  - **`authorizer.For<P>().Query(source)`** (or `access.Query(source)` on a handle) returns an `AuthorizedQuery<T>`: an immutable, grant-free
    *recipe* made of the unfiltered source and quoted shaping steps. It exposes no
    `IQueryable`, `IEnumerable`, `IAsyncEnumerable` or enumerator, and has no I/O.
  - **Shaping:** `Then<TOut>(Expression<Func<IQueryable<T>, IQueryable<TOut>>> shape)`.
    The shape is an **expression tree that the framework never invokes**. At execution, its
    parameter is replaced by the authorized query expression. User code therefore never
    holds an authorized `IQueryable` instance, not even inside a callback.
  - **Shape validation: row membership is preserved (allowlist).** `Then` validates the shape
    before any snapshot or I/O. The check does not depend on grants. Any violation throws
    `AuthorizationConfigurationException`. The guarantee: **every output element is
    derived from an authorized row, a group of authorized rows, or a navigation of an
    authorized row**, so lists, counts and aggregates stay restricted or empty (§5).
    1. **Chain form.** The body is a chain of method calls whose innermost source is the
       shape parameter, which occurs **exactly once**, at that position.
    2. **Allowed operators** (the closed list; anything else is rejected):
       | Class | Operators | Why membership holds |
       |---|---|---|
       | Narrowing | `Where`, `SkipWhile`, `TakeWhile`, `Skip`, `Take`, `SkipLast`, `TakeLast`, `Distinct`, `DistinctBy`, `OfType` | a subset of the input |
       | Ordering | `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `Reverse`, `Order`, `OrderDescending` | the same elements |
       | Per-row projection | `Select` (non-indexed), `Cast` | one output per authorized row |
       | Grouping | `GroupBy` (all overloads without an `IEqualityComparer`) | groups of authorized rows |
       | Navigation expansion | `SelectMany` whose collection selector is a navigation of its own lambda parameter | children of authorized rows |
       | Provider pass-through | contributed by the executor: EF adds `AsNoTracking`, `AsNoTrackingWithIdentityResolution`, `AsTracking`, `AsSplitQuery`, `AsSingleQuery`, `Include`, `ThenInclude`, `TagWith` | no change to rows |
       **Explicitly rejected** because they add or substitute rows, or need a second root:
       `Concat`, `Union`, `UnionBy`, `Intersect`, `IntersectBy`, `Except`, `ExceptBy`,
       `Join`, `GroupJoin`, `LeftJoin`, `RightJoin`, `Zip`, `Append`, `Prepend`,
       `DefaultIfEmpty`, `AsQueryable` over a captured value, and EF `IgnoreQueryFilters`
       and `FromSql*`.
    3. **Additional roots** are any `IQueryable` reachable in a lambda other than through
       its own parameter: a captured `DbSet`, a `db.Set<X>()` call, or another query.
       - They are **admitted only in predicate positions**, which can only narrow: the
         lambdas of `Where`, `SkipWhile` and `TakeWhile`, and the predicates nested in them
         (for example `Where(x => db.Flags.Any(f => f.InvoiceId == x.Id))`).
       - They are **rejected in every other lambda**: `Select`/`SelectMany`/`GroupBy`
         selectors and keys, ordering keys, and terminal selectors (`SumAsync` and so on).
         There, data from an unauthorized source would become output.
       - The shape parameter never appears inside any lambda.
       - Combining two authorized sets is done with two recipes, each with its own
         permission, joined in memory. An authorized join operator is not in this
         Specification.
    4. **Navigations** reached through a lambda's own parameter (`x.Lines`, `x.Company.Name`)
       are allowed. Related data is not separately authorized, which matches §5 and the
       lazy-loading caveat. The documentation states it.
    5. **Mutation-safe recipes.** Each recipe carries a flag that is true only when every
       step is `Where` (or a pass-through `TagWith`/`AsTracking`). Only then is the element
       type the root entity `T` and the target the original rows. `ExecuteDeleteAsync` and
       `ExecuteUpdateAsync` on a recipe without the flag (after `Select`, `Skip`/`Take`,
       ordering, `Distinct`, `GroupBy` or `SelectMany`) throw
       `AuthorizationConfigurationException` before the frame check and before any I/O.
  - **Terminals are framework-owned and closed.** Each returns a **materialized** result:
    - `ToListAsync` returns `IReadOnlyList<T>`, a fully buffered `List<T>`;
    - `FirstOrNoneAsync` and `SingleOrNoneAsync` return `Option<T>`; `CountAsync`,
      `LongCountAsync` and `AnyAsync` return scalars;
    - `SumAsync`, `MinAsync`, `MaxAsync` and `AverageAsync` take an element selector
      `Expression<Func<T, TValue>>`, validated like a non-predicate lambda (rule 3);
    - `ExecuteDeleteAsync` and `ExecuteUpdateAsync(setters)` return the affected row count.
      They run only on mutation-safe recipes (rule 5), only on the EF executor, and
      `ExecuteUpdateAsync` is subject to the bulk-setter policy below.
    There is **no generic terminal callback** and no `TResult` chosen by the caller.
    Grouped aggregates are written as a shape (`GroupBy(...).Select(g => new { g.Key,
    Total = g.Sum(...) })`) followed by `ToListAsync`.
  - **Every terminal call is one authorization operation:**
    1. **Check the frame.** The frame the recipe is bound to (the handle's frame, or the frame current at
       `PermissionRequest.Query`) must be the current innermost frame. Without an identity:
       `Left(IdentityUnavailableException)`.
       Otherwise the call throws `AuthorizationConfigurationException` (programmer error).
       This covers a handle from frame A used under `Begin(B)`, and a handle used after its
       frame ended.
    2. **Get a fresh snapshot.** Refresh if expired (DEC-09). On failure or cancellation,
       return `Left(AccessResolutionException / OperationCanceledException)`, which is
       distinguishable from an empty result.
    3. **Build the expression.** Apply `Where(P)` from that snapshot to the root source
       **first**, then splice in the shaping steps, then the terminal operator
       (`Queryable.Count`, `Take(1)`, and so on). Authorization therefore precedes ordering,
       paging, projection, aggregation and bulk operations, and is translated server-side.
    4. **Run the provider's executor.** It **owns enumeration and reader disposal to
       completion**: the returned `Task` completes only after every row is buffered, or the
       scalar or row count is read, **and** the reader or command is disposed. The
       executor uses `await using` on the enumerator, so disposal also happens on an
       exception or on cancellation.
  - **Consequence: nothing deferred survives the call.** No reader, enumerator,
    `IQueryable` or lazy sequence over authorized rows is reachable after (or during) the
    terminal call, so there is nothing left to guard. Earlier designs relied on a
    `scope.EnsureOpen()` predicate guard. It is **not** used: it could not stop an
    already-open reader, and is never evaluated on an empty source.
  - **Repeated execution** of the same recipe re-runs steps 1–4, refreshing and
    re-evaluating each time. Expiry alone never hides authorized rows (unchanged grants
    give the same rows after a refresh), and a revocation is seen on the next execution.
  - **Materialized data stays usable** after the call. Entities may be tracked by the
    `DbContext` (for example, an update saved by the handler transaction). Lazy-loading
    navigation proxies are outside the contract: they load related data with no
    authorization filter, exactly like any other navigation. The documentation states
    this, and the reference scenario uses explicit `Include`/projection.
- **Executors: one per supported query provider.**
  `IAuthorizedQueryExecutor` (public, in `NEvo.Authorization`) is selected by the
  source's `IQueryProvider`. **The supported providers are**:
  | Provider | Executor | Package | Lists and scalars | Bulk |
  |---|---|---|---|---|
  | LINQ-to-objects (`EnumerableQuery<T>`, `AsQueryable()`) | `EnumerableQueryExecutor` | `NEvo.Authorization` (built in) | synchronous `Queryable` execution into a `List<T>` or scalar, inside the call | `AuthorizationConfigurationException` |
  | EF Core (`IAsyncQueryProvider` of `Microsoft.EntityFrameworkCore`) | `EntityFrameworkQueryExecutor` | **`NEvo.Authorization.EntityFramework`** (new, DEC-10) | `IAsyncQueryProvider.ExecuteAsync` / `AsAsyncEnumerable` with `await using`, buffered into a `List<T>` | `EntityFrameworkQueryableExtensions.ExecuteDeleteAsync` / `ExecuteUpdateAsync` |
  - A source whose provider has no registered executor throws
    `AuthorizationConfigurationException` at `Query(source)`, naming the provider type. The
    executor is chosen there, so `Then` can apply its pass-through operators. Startup
    validation cannot see sources, so this is covered by tests.
  - **Executor contract** (documented on the interface): complete materialization and
    disposal before the returned task completes; never return a lazy sequence; never
    retain the expression; return `Proven` from `ProveUpdateDisjoint` only for a proof
    against the actual mapping of the given source (otherwise `Unprovable`); execute an
    update plan exactly as given. Third-party executors are trusted code, like a query provider.
  - **Update plan.** `ExecuteUpdateAsync` takes an
    `Action<AuthorizedUpdateSetters<T>>`. That builder is write-only and user-facing. The
    core turns it into an **immutable, validated `AuthorizedUpdatePlan<T>`**, which is the
    only thing an executor receives.
    - **Each `AuthorizedAssignment<T>` exposes:**
      - `Target`, a `LambdaExpression` such as `x => x.Status` or
        `x => EF.Property<Guid>(x, "CompanyKey")` (the core treats a target as opaque);
      - `PropertyType`;
      - `Kind` (`Constant` or `Computed`);
      - `ConstantValue` or `ValueExpression`.
    - **Typed translation:** `Accept(IAuthorizedAssignmentVisitor<T>)` calls
      `VisitConstant<TProperty>(Expression<Func<T, TProperty>> target, TProperty value)` or
      `VisitComputed<TProperty>(target, Expression<Func<T, TProperty>> value)`, so a
      separate-assembly executor translates both setter forms **without reflection**. The
      EF executor maps them one-to-one onto EF Core 10's `UpdateSettersBuilder<T>.SetProperty`
      overloads.
    - **Plan rules:**
      - the core creates plans (constructor `internal`), and executors cannot alter them;
      - an empty plan, or two assignments to the same target expression, throws
        `AuthorizationConfigurationException`;
      - a value expression is validated like a non-predicate lambda (no additional roots,
        §3b rule 3).
  - Provider translation and database errors raised during execution are returned as
    `Left(exception)`, after the reader is disposed.
- **Bulk-setter policy (fail closed, R-F9).** A filtered `UPDATE` checks only the rows'
  current state, so **a bulk update must never change a member that the permission's
  scope or conditions read**. It is checked when `ExecuteUpdateAsync` is called, before the
  frame check and before any I/O:
  1. **Protected paths of `(p, T)`, computed by the core without a model.** The core
     walks every dimension binding selector of `T` for p's dimensions and every kind-2
     condition of `(p, T)`. It emits each **complete member-access path** as a
     `ProtectedPath`, a list of segments:
     - `i => i.CompanyId` → one segment;
     - `i => i.Project.Customer.RegionId` → one segment covering the **whole chain**;
     - `i.Lines.Any(l => l.Product.CategoryId == c)` → two segments, `i => i.Lines` and
       `l => l.Product.CategoryId`. A nested lambda whose parameter ranges over a
       navigation chain continues the path with a new segment.
     The core marks the binding or condition **`Unanalyzable(reason)`** instead when:
     - the parameter is used other than as the start of a member chain (passed to a
       method, compared as a whole, or cast);
     - it contains an additional query root (`db.Approvals.Any(..)`);
     - a nested lambda's parameter is not bound to a member chain of the resource.
     Then no update can be proven safe for `(p, T)`.
  2. **Model-aware proof by the executor.** The core calls
     `executor.ProveUpdateDisjoint(source, protectedPaths, plan)`. The call passes the
     **root source of this recipe**, so EF metadata stays inside the adapter. It returns:
     - `UpdateDisjointness.Proven`;
     - `Overlap(protectedPath, target, column)`;
     - `Unprovable(reason)`.
     The EF executor uses the **relational model**
     (`Microsoft.EntityFrameworkCore.Relational`; owner decision on note 9ebf31ff, DEC-10):
     - **Resolves the mapping from the source itself.** It uses the
       `EntityQueryRootExpression.EntityType` at the root of `source.Expression` and that
       entity type's model, *not* a CLR-type lookup. Two `DbContext`s that map the same CLR
       type differently, and shared-type entities, therefore each get their own decision.
       A source without an entity query root is `Unprovable`.
     - **Resolves every step of every protected path, not only the first.** The "read
       set" is the set of store columns P can read. For each segment it walks member by
       member through the actual `IEntityType`, owned or complex type, and adds:
       - for a **scalar** step, the property's columns;
       - for a **reference navigation**, the columns of its `ForeignKey.Properties`
         (including **shadow FK properties**) and of the principal key, on whichever
         side each is stored;
       - for a **collection navigation**, the FK and principal-key columns of the
         relationship; the next segment continues on the target entity type;
       - for an **owned or complex** step, the columns of the members it reads.
       A column is an `IColumn` of the relational model, taken from
       `IProperty.GetTableColumnMappings()`, and identified by
       *(schema-qualified table, column name)*. It does **not** matter which entity type or
       which navigation step reached it. A scalar reached through a navigation into a
       **table-split** dependent, or through a **self-reference** to a row of the same table,
       therefore lands on the same column identity as a root property mapped to it.
     - **Computes the "write set"** of the plan. It resolves each assignment target (a CLR
       member path or `EF.Property<T>(x, "name")`) to an `IProperty` of the root entity,
       its owned types or its complex types, then to all of its table columns
       (`GetTableColumnMappings()`, which covers TPT, TPC and entity splitting).
     - **Decides by column intersection:** an empty `read ∩ write` → `Proven`. Otherwise it
       returns `Overlap`, naming the first shared column. This is sound: `P` can only read
       the read set, and the `UPDATE` changes only the write set.
     - **Returns `Unprovable`** when it cannot exclude same-row or shared storage, or when
       the database can change a column the statement does not name. That means:
       - an `Unanalyzable` path;
       - a member it cannot resolve on the actual type;
       - a target with no table-column mapping;
       - an entity type on a protected path, or the root, mapped to a view, SQL query or
         function rather than a table, because those reads cannot be related to table
         columns;
       - a protected column that is computed (`GetComputedColumnSql()`) or generated on
         update (`ValueGenerated` with `OnUpdate`);
       - a table in the read or write set that declares triggers (`GetDeclaredTriggers()`);
       - a non-relational provider (no relational model);
       - any exception while reading metadata.
       Triggers or computed columns that exist in the database but not in the EF model
       are outside the model, like raw SQL. They are documented as an application
       responsibility.
  3. **No I/O.** The proof reads model metadata only. It runs before the frame check,
     before the snapshot and before any SQL.
  4. **Decision: proven or rejected.** Only `Proven` lets the update proceed.
     - `Overlap` and `Unprovable` throw `AuthorizationConfigurationException`, with the
       protected path, the target and the reason, and point to the per-resource path
       (rule 6).
     - An executor that does not support bulk operations is never asked.
     - The rejection covers **both** setter forms, because the proof examines the
       **target**, never the value.
  5. **Consequence.** Every row the `UPDATE … WHERE P` changes still satisfies P
     afterwards, because P reads no stored column the statement writes.
  6. **Scope-changing changes** (move an invoice to another company, change a field a
     condition reads) go through the **checked per-resource path**:
     - load with `Query(...).Where(..).SingleOrNoneAsync` (`RequireSome` → not found);
     - `EnsureAsync` on the destination (same request or handle, fresh snapshot);
     - mutate the entity;
     - save in the handler transaction (`MoveInvoice`).
     The error message names the protected member and this path.
- **Guard bookkeeping.** Every handle operation, including each terminal call, records
  usage for the guard (§2).

**Clock-controlled verification** (one handle `h` and one recipe
`r = h.Query(Invoices).Then(q => q.OrderBy(i => i.Number))`; an injected test
`TimeProvider`; `MaxAge` = 5 min; EF Core on SQLite unless stated):

| Step | Clock | Provider state | Expected |
|---|---|---|---|
| 1 | t0 | `update@{A}` | `h.EnsureAsync(A)` → `Right`. `r.ToListAsync()` → A rows. |
| 2 | t0+4m59s | A revoked | `h.EnsureAsync(A)` → `Right` (within the bound, per DEC-09). `r` → A rows. |
| 3 | t0+5m01s | `update@{A}` **unchanged** | `r.ToListAsync()` → refresh → **A rows** (expiry alone hides nothing) |
| 4 | t0+10m02s | A revoked | `h.EnsureAsync(A)` → refresh → `Left(PermissionDenied)`. `h.IsAllowedAsync(invoiceA)` → `Right(false)`. `r.ToListAsync()` → empty. `r.CountAsync()` → 0. |
| 5 | t0+15m03s | provider down | `h.EnsureAsync`, `h.IsAllowedAsync`, `r.ToListAsync`, `r.CountAsync` and `r.ExecuteDeleteAsync` → `Left(AccessResolutionException)`, never an empty `Right` and never old grants. No SQL is sent. |
| 6 | t0+20m04s | up, `update@{A}` restored | Every operation → refresh → `Right` with A |
| 7 | any | any | **Repeated execution:** `r` executed twice across a revocation boundary reflects each refresh |
| 8 | any | any | **Frame switch:** `h.EnsureAsync` and `r.ToListAsync` inside `Begin(B)` → `AuthorizationConfigurationException`. After B is disposed, they work again under A. |
| 9 | any | `update@{A}`, 3 rows | **Reader lifetime:** a `DbDataReader`/`DbCommand` interceptor records open and dispose. For `ToListAsync`, `FirstOrNoneAsync`, `CountAsync` and `SumAsync`, every reader is disposed **before** the returned task completes. The returned list is a `List<T>` whose rows stay readable after the call while the connection is closed. A cancellation after the first row (via a slow interceptor) → `Left(OperationCanceledException)`, and the reader is disposed. |
| 10 | any | any | **No deferred escape:** a reflection test asserts that no public member of `PermissionAccess`/`AuthorizedQuery<T>` returns or accepts a delegate receiving `IQueryable`, `IEnumerable<T>` (other than `IReadOnlyList<T>` backed by `List<T>`), `IAsyncEnumerable<T>` or an enumerator. Shapes that reference the parameter twice, inside a nested lambda, or in a projection (`q => q.Select(i => q.Count())`, `q => q.Select(i => new Holder(q))`) → `AuthorizationConfigurationException` from `Then`. |
| 11 | any | empty table | **Empty source:** `r.ToListAsync()` → `Right(empty)`. After revocation → `Right(empty)` without leaking. With the provider down → `Left(AccessResolutionException)`, not `Right(empty)`. Executing the same recipe again after rows are inserted (still granted) → the rows. No path depends on a predicate being evaluated per element. |
| 12 | any | any | **Server-side composition:** a command interceptor captures the SQL. `r.Then(Skip(10).Take(5)).ToListAsync` has the authorization `WHERE` before `ORDER BY`/`LIMIT`/`OFFSET`. `CountAsync` and `SumAsync` are `COUNT`/`SUM` over the filtered set. `ExecuteDeleteAsync` and `ExecuteUpdateAsync` are single `DELETE`/`UPDATE … WHERE` statements affecting only authorized rows. A grouped aggregate shape runs as one `GROUP BY`. |
| 13 | any | LINQ-to-objects source | Steps 3–8 and 11 pass with `EnumerableQueryExecutor`. A bulk call → `AuthorizationConfigurationException`. An unregistered provider (a test `IQueryProvider`) → `AuthorizationConfigurationException`. |
| 14 | t0+4m59s → 5m01s | A revoked after lookup | `MoveInvoice`: the lookup via `SingleOrNoneAsync` finds the invoice. The destination `EnsureAsync` refreshes and denies. The transaction rolls back. |
| 15 | any | `read@{A}`; table has A and B rows | **Shape allowlist, rejected before execution:** `Then(q => q.Concat(db.Invoices))`, `Union`, `Intersect`, `Except`, `Join`, `Append`, `DefaultIfEmpty`, `IgnoreQueryFilters`, and `Select(x => db.Invoices.Count())` (extra root in a selector) all throw `AuthorizationConfigurationException` from `Then`. The provider spy records **no** snapshot resolution, and the command interceptor records **no** SQL. **Accepted and correct:** paging (`OrderBy.Skip.Take`), `Select` projection, `GroupBy(CompanyId).Select(g => new { g.Key, Total = g.Sum(..) })`, `SelectMany(x => x.Lines)`, `Include`, `Where(x => db.Flags.Any(...))` (extra root in a predicate). Each returns only A-derived elements, and `CountAsync` equals the A row count. |
| 16 | any | `delete@{A}` | **Mutation shapes:** `ExecuteDeleteAsync` on `Then(Where(..))` deletes only matching A rows. On `Then(OrderBy..Take(1))`, `Then(Select(..))` or `Then(Distinct())` it throws `AuthorizationConfigurationException` before any snapshot or SQL, and the table is unchanged. |
| 17 | any | `update@{A}`, destination B not granted; invoice `i1` in A | **Bulk-setter policy:** `ExecuteUpdateAsync(s => s.SetProperty(x => x.CompanyId, B))` and the expression form `SetProperty(x => x.CompanyId, x => x.PreviousCompanyId)` both throw `AuthorizationConfigurationException`. No snapshot is resolved and no SQL is sent, and `i1` is unchanged (re-read). Setting `Amount` while a kind-2 condition of `(update, Invoice)` reads `Amount` is rejected. A binding that passes the whole entity to a method (`Unanalyzable`) rejects every update. **Supported:** `SetProperty(x => x.Status, Archived)` and `SetProperty(x => x.Note, x => x.Note + "!")` → `Right(n)`. Only authorized rows change (one `UPDATE … WHERE`). The per-resource `MoveInvoice` to B → `Left(PermissionDenied)`, and `i1` is unchanged. |
| 18 | any | same CLR `Invoice` in two contexts; binding `i => i.Company.Id` | **Model-aware proof.** `CtxA` maps the FK as the CLR property `CompanyId`. `CtxB` maps it as the shadow property `CompanyKey`, and maps the CLR `CompanyId` as a plain column. The proof uses each source's mapping: <ul><li>`CtxA`: `SetProperty(x => x.CompanyId, ..)` → rejected (overlap).</li><li>`CtxB`: the same setter → proven, and executes.</li><li>`CtxB`: `SetProperty(x => EF.Property<Guid>(x, "CompanyKey"), ..)` → rejected (shadow FK overlap), in both setter forms.</li><li>`CtxC` maps `LegacyCode` and `CompanyId` to the **same column** → setting `LegacyCode` → rejected (column overlap).</li><li>Shared-type entity or keyless source with no entity query root → `Unprovable` → rejected.</li></ul> In every rejected case, no SQL is sent and the row is unchanged. |
| 19 | any | test executor in a separate test assembly | **Separate-assembly executor.** It references only the public `NEvo.Authorization` API. Through `IAuthorizedAssignmentVisitor<T>` it receives both setter forms (constant and computed) with their typed targets and values, and translates them into a recorded update. It cannot construct or alter a plan. Returning `Unprovable` from its proof rejects the update before its `ExecuteUpdateAsync` is called. An exception thrown by the proof is treated as `Unprovable`. |
| 21 | any | `read@{A}`; A rows with values 0 and 5 | **Common path and Option.** <ul><li>`For<Read>().Query(src).Where(..).OrderBy(..).Skip(..).Take(..).Select(..)` produces the same SQL as the equivalent `Then` chain, with the authorization `WHERE` first.</li><li>A recipe created by `PermissionRequest.Query` under A and executed inside `Begin(B)` → `AuthorizationConfigurationException`. With no identity → `Left(IdentityUnavailableException)`, and no SQL.</li><li>`Where(..).ExecuteDeleteAsync` is allowed. `OrderBy(..).ExecuteDeleteAsync` is rejected before any I/O.</li><li>`Select(x => x.Value).FirstOrNoneAsync` over a row with value 0 → `Right(Some(0))`; over no visible row → `Right(None)`; with the provider down → `Left(AccessResolutionException)`.</li><li>`MaxAsync` on an empty authorized set → `Right(None)`.</li></ul> |
| 20 | any | table splitting and self-reference | **Whole-path proof.** <ul><li>**Table split:** `Invoice` and `InvoiceRouting` share the `Invoices` table. The binding is `i => i.Routing.CompanyId`, where `InvoiceRouting.CompanyId` maps to column `Invoices.CompanyId`, and the root also maps `Invoice.OwnerCompanyId` to that same column. `ExecuteUpdateAsync(s => s.SetProperty(x => x.OwnerCompanyId, B))` and the computed form are rejected with `Overlap(column Invoices.CompanyId)` before any snapshot or SQL; the row is unchanged.</li><li>**Self-reference:** the binding is `i => i.Parent.CompanyId` (same table). Setting `CompanyId` → `Overlap`, even though the root-level member read is only the `Parent` FK.</li><li>**Collection segment:** the condition is `i.Lines.Any(l => l.Product.CategoryId == c)`; a setter on an unrelated `Invoices` column → `Proven`.</li><li>Each of these → `Unprovable`: a protected computed column, a declared trigger on `Invoices`, a path entity mapped to a view, a condition with an additional root (`Unanalyzable`), and an InMemory (non-relational) source.</li></ul> |

### 3a. Separate concern: provider calls, transaction placement and snapshot consistency

Lazy resolution and refresh-on-expiry (DEC-09) mean that a resolution or refresh can run
wherever the first or next authorization operation runs. That includes:
- handler stage 200, inside an open message transaction;
- handler code, inside the handler transaction.

This section analyses the consequences without changing the approved semantics.

| Concern | Level 1–3 providers (built now) | Level 4 remote provider (designed) |
|---|---|---|
| **Provider call inside a transaction** | `LocalRoleAccessProvider` is in-memory. `IamAccessProvider` reads through its **own read-only `IamDbContext` instance**, created by `IDbContextFactory<IamDbContext>` (no tracking, never written, **not** enlisted in any coordinator transaction). It is distinct from the scoped, `nevo-iam`-enlisted write instance of §7b, so resolving access inside a business-store transaction never triggers cross-store enlistment. It uses its own pooled connection. That costs short extra latency and a second connection while the business transaction is open. No distributed lock coupling arises, because IAM tables are not written by business transactions. | A network call while locks are held. Latency and outages extend lock duration. The outage outcome is a fail-closed rollback. |
| **Snapshot consistency within one transactional operation** | Two checks in the same transaction can straddle a refresh, so the second check sees newer grants. Each check is evaluated against data no older than the bound. This is the approved freshness semantics, and it never widens access beyond the current grants. | The same |
| **Failure outcome** | Rollback of the open transaction(s) and no inbox registration, so redelivery is possible | The same, more frequently under outages |

**Design position in this delivery:** no extra constraint is added. Levels 1–3 ship only
in-process providers, for which the in-transaction cost is bounded and the failure mode
is fail-closed rollback. The usage guide recommends calling
`IAuthorizer.For<…>().GetAccessAsync` before heavy transactional work where the handler
controls ordering.

**Level 4 deferral (owner decision 5aa1d9eb).** The Level 4 specification will choose the remote-provider transaction policy. Candidates include opt-in prefetch for statically declared requirements, transaction-duration pinning with an explicit reconsideration of freshness, and relying on cache and timeouts. Prefetch can reduce latency. Dynamic checks, direct authorization-context use and expiry during processing can still require a provider call inside a transaction.

Levels 1–3 use DEC-09 for both attribute-based and programmatic checks. This delivery adds no pinning, mandatory prefetch, remote-provider transaction restriction or speculative extension point.

**Verification:**
- With the message transaction enabled:
  - an authenticated message without requirements runs while the provider is down;
  - the first requirement resolves once;
  - a retry and a nested command reuse the memo;
  - an expired snapshot refreshes and the operation succeeds with the new grants;
  - a failing refresh denies (fail closed) and rolls back the message transaction and
    its inbox row.
- Guard: a first delivery with an unchecked scoped invocation rolls back; a duplicate
  delivery stays `Right`; a checked invocation passes.
- Frames: in a nested `Begin(A)`/`Begin(B)` before expiry, A keeps its original memo
  after B is disposed, and claim-derived local roles differ between A and B.

### 4. Provider contract and normalization

- Exactly one `IAccessProvider` is active. Built-in providers:

  | Provider | Package | Capabilities | Source of roles and grants |
  |---|---|---|---|
  | `LocalRoleAccessProvider` | Authorization | `Grants`. `SubjectResolution` only when every assignment is keyed by principal id. | Roles defined in code or configuration. Assignments keyed by principal id and/or by claim value (for example `role`). |
  | `IamAccessProvider` | Iam | `Grants \| SubjectResolution` | IAM store |

- Resolution steps:
  1. Validate the request: if `Subject` is present and differs from the actor, the
     provider must have `SubjectResolution`. Otherwise
     `Left(AccessResolutionException: SubjectResolutionNotSupported)`.
  2. The provider produces raw roles, assignments and direct grants.
  3. `GrantNormalizer` produces effective grants plus diagnostics. Diagnostics are logged,
     and invalid elements contribute nothing.
  4. The snapshot keeps only grants whose `PermissionId` is in the registry, because
     unknown ids are irrelevant to this application.

- **Normalizer semantics** (DEC-03/04/05):
  - A role contributes its permission set.
  - An assignment `(role, scope S, restrictions R[p])` produces, for each p in the role:
    `constraints = S ∩ R[p]` when `R[p]` exists, else `S`.
    - `R[p]` must be a subset of `S` on each dimension. Otherwise the whole assignment is
      invalid and contributes nothing.
    - `Unrestricted ∩ X = X`.
    - A restriction on a permission the role does not grant has no effect here: a stored IAM
      assignment may keep one after a role edit, and `AssignRole` refuses a new one. In **local
      roles** it is a configuration mistake (DEC-34):
      - `Assign` and `BindConfiguration`: an assignment that restricts a permission **its role**
        does not grant contributes nothing;
      - `AssignFromClaim(type, configure)`: the same configuration serves every role of the claim
        type, so it is a mistake only when **no defined role** grants the permission. Then that
        claim source contributes nothing. Otherwise each role gets the restrictions of the
        permissions it grants, and a role that grants none of them is not affected;
      - a scoped claim value (DEC-28) already contributes nothing in that case.

      The configuration is static, so `LocalRolesBuilder.Build()` checks it once, after all roles
      are known. It leaves the invalid parts out of the definition and records one
      `RestrictionOnUngrantedPermission` per mistake in the internal
      `LocalRolesDefinition.Diagnostics`. The normalizer never sees them, and `AccessSource` is
      unchanged. The startup validation reads that list: with `StrictGrantDiagnostics` it fails
      together with the normalizer's diagnostics, otherwise it logs each as a Warning, once, at
      startup.
  - A direct grant `(p, constraints)` is taken as is.
  - The grant set is an additive union. Duplicates are kept separate, and set unions are
    not merged across grants, so correlated dimensions are preserved (R-S5).
  - For each grant and its permission p:
    - A constrained dimension that p does not declare makes the grant **inapplicable** to
      p (DEC-04).
    - A dimension p declares that is missing from the grant means **no access** through
      that grant.
    - An empty `Values{}` means no access.

### 5. Enforcement semantics

- **One predicate for every path.** For permission p and resource T:

  ```
  P(x) = OR over applicable grants g of p:
             ( AND over declared dimensions d of p: g[d] = Unrestricted ? true : g[d].Values ∋ binding(T,d)(x) )
             AND ( AND over kind-2 conditions of (p, T): c(x, ctx) )
  no applicable grants → false
  ```

  For an **unscoped** p, the dimension part is empty (true). `P(x)` is then
  `anyGrant AND kind-2 conditions`, so **conditions still apply per resource**.
- **`AuthorizedQuery` terminals** apply `Where(P)` from a fresh snapshot, then the shaping
  steps, through the provider's executor, which owns reader lifetime (§3b). `Query` throws
  `AuthorizationConfigurationException` in two cases:
  - a declared dimension has no binding for T;
  - kind-3 conditions exist for (p, T).

  The result is always restricted or empty, never unrestricted, unless explicit
  `Unrestricted` grants exist and no conditions narrow them.
- **`IsAllowedAsync(T)`** evaluates the compiled `P` on a fresh snapshot and returns
  `Right(bool)`. It throws when kind-3 conditions exist for (p, T); use `EnsureAsync`
  instead. Null member values are never contained, which matches SQL `IN` with NULL.
- **`EnsureAsync(T)`** evaluates `P`, then every kind-3 condition for (p, T). Any false
  result gives `Left(PermissionDeniedException)`.
- **Message-level checks always use `EnsureAsync`** (§2). Kind-3 conditions on message
  types are therefore supported, and a false kind-2 or kind-3 condition denies both on the
  message path and through `AuthorizedQuery` terminals and `EnsureAsync`.
- **Verification:** for kind-2 and kind-3 conditions on scoped and unscoped permissions, a
  false condition denies on the message path, through `EnsureAsync`, and (kind-2) yields
  no rows through `AuthorizedQuery` terminals.
- **Read by id:** `authorizer.For<ReadInvoices>().Query(db.Invoices).Where(x => x.Id == id).SingleOrNoneAsync(ct).RequireSome(() => new InvoiceNotFoundException(id))`. A
  missing row and an inaccessible row are indistinguishable. In both cases the handler
  returns `Left(new XxxNotFoundException(...))`, where the exception derives from
  `NEvo.Messaging.ResourceNotFoundException` (a new public type in `NEvo.Messaging`). It
  maps to **404** (§6), so there is no existence leak (N6 default). Only an explicit authorization failure (a missing grant, or a failed
  destination `Ensure`) yields 403.
- **Create:** `Ensure` on a target built from **trusted** data. A related entity is loaded
  through `Query` of its own permission.
- **Update:** load through `Query` of the update permission, then `EnsureAsync` (same request, freshness re-checked) on the
  destination when scope-bearing fields change. Both happen inside the handler
  transaction.
- **Delete:** load through `Query` of the delete permission, or `ExecuteDeleteAsync` on it.
- **Bulk operations** are `AuthorizedQuery.ExecuteDeleteAsync`/`ExecuteUpdateAsync` (EF
  executor), only on mutation-safe (`Where`-only) recipes, always over the filtered query.
  A bulk update may not write any member the permission's bindings or kind-2 conditions
  read (the bulk-setter policy, §3b). Updates that change scope-bearing fields use the
  per-resource **Update** path above, so the destination is always checked. Raw SQL is outside authorization and is documented as such.

### 6. HTTP edge

- The `NEvo.Web.Authorization` adapter registers an `IAuthorizationPolicyProvider` for
  policies named `nevo:perm:<id>`, plus a requirement handler that calls `IAuthorizer`
  (presence check).
- The endpoint helper `RequirePermission<T>()` sets that policy. Endpoint-level checks
  complement message-level checks and do not replace them.
- `NEvo.Messaging.Web` maps the result on every endpoint (command, query and `/dispatch`).
  It matches on the BCL type `UnauthorizedAccessException` and on the `NEvo.Messaging` type
  `ResourceNotFoundException`, so it has no authorization reference:

  | `Left` type | Status |
  |---|---|
  | `UnauthorizedAccessException` (including `PermissionDeniedException`, `IdentityUnavailableException`, `DelegationRejectedException`) | 403 |
  | `ResourceNotFoundException` (only an *intentional* application not-found result; an absent row and an inaccessible row look alike) | 404 |
  | anything else, **including** `KeyNotFoundException` and other internal errors | 500 (existing generic handling unchanged) |

  N6 is scoped to deliberate not-found results. An accidental dictionary
  `KeyNotFoundException` stays a 500.

### 7. IAM flows (level 3)

- **Catalog sync.** A hosted service runs at startup, in embedded mode.
  - It takes the registry descriptors and upserts by `(source, PermissionId)`. The
    descriptor hash serves as the version.
  - Changes are audited.
  - A permission absent from the current registry for **its own source** is marked
    `Missing`, never deleted.
  - Other sources are untouched.
  - Sync is idempotent, and safe when several hosts start together (§7e).
  - **Nothing is granted automatically** (R-S7).
- **Templates (G2).**
  - The application registers role templates.
  - Sync creates an editable role from a template only if no role has that template id.
  - If the template hash changes, sync creates a `RoleTemplateProposal`, which is audited.
    An administrator applies or dismisses it.
- **System role `iam-administrator`.** NEvo.Iam provides it as a system role template. It
  holds every IAM permission (the six `iam.*` permissions above, plus the account and client
  permissions of §7a when `NEvo.Iam.Identity` is installed), unscoped. Startup sync
  provisions it **before** the bootstrap service runs, with the G2 rules: it is created
  once, and a later change of its definition becomes an audited proposal, never a silent
  escalation (R-S7). The host operator can approve that exact version in configuration (§7e). Administrators cannot delete it. The role holds **only** the IAM
  management permissions named here. Holding it neither exempts a principal from
  anti-escalation nor authorizes granting business permissions (DEC-17). Business authority
  comes from explicit bootstrap grants (see "Bootstrap") or from normal delegation by a
  principal who already holds the grants.
- **Persistence.** IAM uses one relational `IamDbContext` (schema `iam`), with the provider
  configured by the host (`UseDbContext`). It is the **single persistence and transaction
  boundary** for IAM management, the durable audit records, and (with `NEvo.Iam.Identity`)
  the ASP.NET Core Identity and OpenIddict EF stores (§7b, DEC-18). NEvo.Iam ships entity
  configurations only. The host generates and applies migrations, for example with
  `AddMigrationWorker<IamDbContext>()`, per the package-boundaries rule that production EF
  packages leave the provider to the application.
- **Subjects in IAM.** Every assignment, direct grant, audit entry, bootstrap record and
  lookup uses the principal key `(SubjectKind, SubjectId)` (§1a). Commands and queries take
  a typed `SubjectRef(kind, id)`. Configuration uses the canonical `kind:id` string.
  `IamAccessProvider` looks up by both columns.
  - **Uniqueness (DEC-15).** The subject pair is a non-unique lookup index in assignments,
    direct grants, audit entries and bootstrap runs. A further unique constraint may only
    express the business identity of the record itself (for example an assignment id, or
    one assignment per subject, role and scope), never "one record per subject". No
    separate principal table is added only for uniqueness: account principals are unique
    in the identity store, and IAM keys principals by the pair.
  - **Verification:** a subject holds several role assignments (with different scopes)
    and several direct grants at once; role-derived and direct grants coexist and resolve
    correctly; `user:x` and `service:x` stay fully isolated; repeated audited bootstrap
    recovery for the same subject has no uniqueness conflict.
- **Assignment writes.** Each write is validated against the catalog: the permission
  exists; dimensions are declared (DEC-04); restrictions are subsets of the assignment
  scope (DEC-03).
- **Anti-escalation.** The actor needs `iam.access.manage`, and **can only grant what they
  hold**. Every resulting effective grant must be covered by one of the actor's own
  effective grants (per dimension, a subset or `Unrestricted`). Role edits use the same
  rule for every existing assignee. The resulting grants are computed by the same component
  that enforcement and inspection use (§7c). Concurrent role edits and assignments of the same
  role cannot bypass the rule (§7d). The rule applies to **every** management operation,
  including those performed by holders of `iam-administrator` (DEC-17). The bootstrap
  run and the approved system-role upgrade (§7e) are host-controlled and are not management
  operations.
- **Bootstrap: durable, one-time, safe across concurrent hosts.**
  - **State.** The table `iam.BootstrapRuns` has primary key `Nonce`, plus `CompletedAt`,
    `Subject` and `AuditEntryId`. A completed run is a row. The current role assignments
    are **not** consulted.
  - **Trigger.** On startup, the hosted bootstrap service reads three settings:
    - `Iam:Bootstrap:AdministratorSubject` (a `kind:id` value);
    - `Iam:Bootstrap:Nonce` (default `initial`);
    - `Iam:Bootstrap:Grants` (optional): a list of permission ids (DEC-17).

    If the subject and the nonce are set and no `BootstrapRuns` row with that nonce exists,
    the service first **validates** the whole configuration and then runs **one
    transaction**. That transaction inserts the `BootstrapRuns(nonce)` row, assigns the
    system role `iam-administrator` to the subject, writes one direct grant per configured
    permission and writes the audit entries.
  - **Bootstrap grants (DEC-17).** This is a privileged, host-controlled mechanism for
    establishing and recovering trust. It is not a general authorization bypass.
    - Each entry must name a **business permission** that is registered in the catalog
      and not `Missing`. The IAM management permissions are **not** business permissions:
      the six `iam.*` permissions of `NEvo.Iam` and the three of `NEvo.Iam.Identity`
      (§7a). They are identified by their defining assembly, not by their id prefix.
      Authority over them comes only from the `iam-administrator` role. An unknown,
      `Missing` or malformed id, or an IAM management permission, fails bootstrap
      validation before any state write. **No state and no success audit** are written:
      no run row, assignment or grant. The run's failure is recorded by the **independent
      failure audit writer** (§7b) as `bootstrap.validation-failed`, with the offending ids
      and no secrets. The host fails to start, so the misconfiguration is visible.
    - Each permission is granted directly to the bootstrap subject, `Unrestricted` on every
      dimension the permission declares, and nothing more. The grant does not bypass
      any independent isolation boundary (level 5, for example a tenant; §8a). An
      unscoped permission is granted as a plain grant.
    - Provenance is `bootstrap:<nonce>`. Each grant is audited in the same transaction as
      the nonce consumption and the role assignment. If any part fails, everything rolls
      back.
    - **Replay:** a nonce that has already been consumed creates no grants, even if the
      list has changed.
    - **No automatic grants:** a permission registered later is never granted
      automatically: not to bootstrap subjects, not to `iam-administrator`, not to anyone
      (R-S7). A business permission is granted either by a recovery run with a new nonce whose
      list names it, or by normal delegation from a principal who holds it (anti-escalation
      applies). A new IAM management permission reaches `iam-administrator` only through a
      proposal or the approved upgrade of §7e.
  - **Concurrency.** Two hosts racing both try to insert the same primary key. The loser
    gets a unique-key violation and rolls back its whole transaction: no assignment, no
    grant, no audit. It treats bootstrap as completed. A lost race is not a failed
    security operation, so it writes no failure audit, only an Information log. The
    winning run's records exist **exactly once**:
    - one `BootstrapRuns` row;
    - one `iam-administrator` assignment;
    - one direct grant per configured bootstrap permission;
    - the success audit entries of that run: one per state change (the assignment and each
      grant), each linked to the run.
  - **Restart after revocation.** If an administrator revokes the bootstrapped
    assignment, a restart finds the `initial` row and does nothing. The administrator is
    **not** restored. A warning is logged while the setting remains configured.
  - **Recovery** (all administrators lost). The operator sets a **new**
    `Iam:Bootstrap:Nonce` value (and the subject) and restarts. Exactly one new run
    happens and is audited as recovery. Reusing a nonce has no effect. Recovery requires
    configuration access to the host, which is the trust anchor.
  - Bootstrap never creates users or passwords.
  - **Verification:**
    - first start assigns;
    - revoke, then restart, does not re-assign;
    - a new nonce re-assigns once;
    - configured grants are written atomically with the run;
    - an unknown permission, and a registered **IAM management permission** (for example
      `iam.access.manage`) in `Iam:Bootstrap:Grants`, each fail validation:
      - no run row, assignment, grant or success audit entry is written;
      - exactly one `bootstrap.validation-failed` failure audit record exists, checked in a
        fresh scope;
    - a replayed nonce adds no grant;
    - a recovery nonce with an extended list grants the new permission once and is audited
      as recovery;
    - a permission registered after bootstrap is held by nobody until granted explicitly;
    - the bootstrap subject delegates a narrower scoped grant through `AssignRole` or
      `GrantPermission`, and the anti-escalation rule rejects both a permission it does not
      hold and a scope wider than its own;
    - two hosts started concurrently against one database (SQLite file, two service
      providers) produce one run, one assignment, one grant per configured permission and
      that run's success audit entries exactly once. The loser leaves no records.
- **Identity** (`NEvo.Iam.Identity`):
  - Enabled flows: authorization code with mandatory PKCE, client credentials, and refresh
    token. Password and implicit flows are not enabled.
  - Signing and encryption keys:
    - **outside Development:** configured certificates are required, otherwise startup
      fails;
    - **in Development:** development certificates.
  - Access tokens carry `sub`, `principal_kind` (`user` or `service`), `name` (users only),
    `client_id`, `scope`, `aud`, `iss`, `exp` and, for a user who signed in with a second factor,
    `amr` (§7f), and **no** roles or permissions. For
    client credentials, `sub` = `client_id` and `principal_kind` = `service` (§1a).
  - The interactive login UI is provided by the host. The reference example ships a
    minimal one.

### 7a. Account protections and security audit (owner decision on b4b7daac, DEC-16)

**Ownership.**

| Owner | Responsibility |
|---|---|
| Identity module (`NEvo.Iam.Identity`, ASP.NET Core Identity) | Account lifecycle and account protection policies |
| Authentication integration (`NEvo.Iam.Identity`, OpenIddict and cookies) | Token and session security |
| Host | Deployment-specific security configuration: HTTPS, certificate and secret provisioning, infrastructure protections and infrastructure audit |

Host ownership does not remove the duty to ship secure defaults, validate configuration at
startup and document production obligations. No custom protocol or cryptography: protocol
and token security come from ASP.NET Core Identity and OpenIddict.

**Mandatory protections for locally managed accounts:**
- password hashing through ASP.NET Core Identity and an enforced password policy;
- failed-login lockout, plus rate limiting or equivalent abuse protection on login,
  password reset and token endpoints;
- secure password reset and recovery, with no account enumeration (same response for
  known and unknown accounts);
- account deactivation and reactivation;
- session and refresh-token revocation;
- MFA for privileged human accounts in production. A privileged account is one whose
  effective access (§7c) contains any IAM management permission. Outside Development, such an account must use MFA (ASP.NET Core
  Identity TOTP) before a token or session is issued to it. It enrolls through the separate
  enrollment flow (DEC-29). A session or token without MFA never has management access, and such a
  session ends (DEC-31); both are in §7f. When a trusted external IdP
  authenticates the account, its `amr` claim must prove MFA. External federation is
  level 5, so only local accounts are built now.
- CSRF protection, secure cookie settings and secure authentication defaults on the web
  flows.

**Security audit.** Audit covers every supported security-sensitive operation of this
delivery:
- user creation, deactivation, reactivation and deletion;
- password changes, resets and administrative credential operations;
- successful and failed authentication, and lockout;
- MFA enrollment, removal and recovery;
- administrative session and token revocation;
- permission catalog, role, assignment, direct grant and scope changes;
- OAuth client registration and security-sensitive client changes (redirect URIs,
  credential rotation);
- security policy configuration changes that are managed through IAM;
- every bootstrap and recovery run.

External identity linking is audited once federation is built (level 5).

Each record holds:
- the actor and the affected subject or resource;
- the operation and its outcome;
- the timestamp, the application context (a fixed label of the host) and correlation data
  when available. Trusted context entries, for example a tenant, are added at level 5 (§8a).

Records are append-only: IAM exposes no update or delete path for them, and reading them
needs `iam.audit.read`. Database-level protection is a documented host obligation. Records
never contain passwords, tokens, client secrets, private keys or recovery codes.

- A **successful** state change commits together with its audit record in the same
  transaction, so it never succeeds without that record.
- A **failed** security operation (failed login, denied management command, failed
  reset) is written by a separate audit writer, in its own transaction, so it survives
  the rollback of the business transaction. The persistence and transaction mechanics of
  both paths are in §7b.
- Routine snapshot reads and successful token validations are not audited one by one.
- Operations IAM cannot observe (infrastructure certificate replacement, deployment
  configuration) are host-owned. IAM validates the configuration it reads and records
  only the events it can observe reliably.

**Management surface.** `NEvo.Iam.Identity` contributes the unscoped permissions
`iam.accounts.read`, `iam.accounts.manage` and `iam.clients.manage`. Its CQRS operations,
audited and authorized like the other IAM operations, are:
- account lifecycle: create, deactivate, reactivate and delete;
- administrative password reset;
- MFA reset, and issuing an enrollment code for recovery (§7f);
- session and refresh-token revocation;
- OAuth client registration and changes (redirect URIs, secret rotation), only with redirect
  URIs the host trusts (§7f).

The anti-escalation rule applies to these operations too. The command shapes are finalized
in the identity Task and recorded in the package doc.

This does not expand the delivery into a complete identity platform. Advanced identity
capabilities stay subject to the approved scope.

### 7b. IAM persistence and transaction boundary (owner decision b25fd908 on 9ac71b90, DEC-18)

> **Audit mechanism extracted (DEC-22).** The audit mechanism described in this section is
> implemented by the new `NEvo.Audit`, `NEvo.Audit.EntityFramework` and
> `NEvo.Messaging.Audit` packages, designed in the separate document **`audit.md`**. NEvo.Iam
> is their first consumer. That covers:
> - the operation entries and stages 150/460;
> - the success writer and completeness;
> - the final-outcome observer, rules 1–8 and the failure writer;
> - `OutcomeUnknown` reconciliation;
> - audit-only and append-only mode;
> - redaction, health and the counter.
>
> The semantics below are unchanged. Where this section names an IAM type that `audit.md` §9
> replaces (`IIamOperations`, `IIamAuditWriter`, `IamFailureAuditEntry`,
> `IamOutcomeObserver`, `IamTransactionOwnershipGuard`, `nevo-iam-audit`, …), read the
> `audit.md` name. **`audit.md` wins on any difference.** IAM keeps the IAM-specific rules
> listed in `audit.md` §9: the command guard, the protocol scope, read-only contexts, the
> startup rows and the IAM events.

**One relational persistence boundary.** In this delivery, embedded and standalone IAM use
**one `IamDbContext` and one local transaction** for every IAM-managed write. That covers:

| Logical module | Entities in `IamDbContext` | Store implementation |
|---|---|---|
| IAM management (`NEvo.Iam`) | catalog, roles, templates and proposals, assignments, direct grants, bootstrap runs | internal NEvo.Iam stores |
| Security audit (`NEvo.Iam`) | append-only audit records | `IIamAuditWriter` (success), `IIamFailureAuditWriter` (failure) |
| Accounts (`NEvo.Iam.Identity`) | Identity users, user claims, logins and user tokens (authenticator keys, recovery codes) | `UserOnlyStore<IamUser, IamDbContext, string>` (IAM roles replace Identity roles) |
| OAuth/OIDC (`NEvo.Iam.Identity`) | OpenIddict applications, scopes, authorizations and tokens | OpenIddict EF Core stores with `UseDbContext<IamDbContext>()` |

- **Logical boundaries stay independent.** A shared context is not a shared domain model.
  - `NEvo.Iam` owns `IamDbContext`, but the model is composed from
    **`IIamModelContributor`s**. `NEvo.Iam` registers the management and audit
    configuration. `NEvo.Iam.Identity` registers the Identity entity configuration and
    OpenIddict's `ModelBuilder.UseOpenIddict<…>()`, all in schema `iam`.
  - `NEvo.Iam` therefore never references Identity or OpenIddict (package rules
    unchanged). The model cache key includes the contributor set, so hosts with and
    without `NEvo.Iam.Identity` get the correct model.
  - No navigation crosses module entities. Modules link only by keys, for example the
    subject `(kind, id)`. Each module reads and writes only its own entity sets, through
    its own stores.
- **Host-controlled settings:**
  - the relational provider, the connection and provider options (`IamBuilder.UseDbContext`);
  - migrations;
  - whether the IAM database is the business database or a physically separate one.
  Business modules never use or reference `IamDbContext`.

**Registration.** `IamBuilder.UseDbContext(configure)`:
- also registers `IDbContextFactory<IamDbContext>` for **read-only** instances: the access provider (§3a) and audit queries. These are not enlisted and are never written; the guard rejects security writes on them;
- registers `IamDbContext` as **scoped**: one instance per DI scope, shared by every IAM,
  Identity, OpenIddict and audit store in that scope;
- registers it with NEvo transaction coordination under the store key
  **`IamPersistence.StoreKey` (`"nevo-iam"`)** (`AddEntityFrameworkTransactions`);
- enlists every resolved instance (`IEfTransactionCoordinator.EnlistDbContext(ctx,
  "nevo-iam")`), as `AddTransactionalDbContext` does;
- adds the `IamTransactionGuard` interceptors (below).

`AddNevoIamIdentity` registers the Identity user store and OpenIddict EF stores against
`IamDbContext` itself. The host does not call `AddEntityFrameworkStores` or
`UseEntityFrameworkCore()` for them.

**Transaction ownership: the shared foundation (§2b) owns every boundary.**
- **Each IAM state-changing operation runs in exactly one transaction on `"nevo-iam"`.
  That transaction is opened by the shared transaction engine (§2b) and, below it, the
  single `EfTransactionCoordinator`:**
  - **IAM and Identity CQRS commands** (§7, §7a management surface): the message
    boundary (stage 500) with the store key `IamPersistence.StoreKey`, through the
    `[Transactional(StoreKey = …)]` metadata. It uses the same engine (§2b).
  - **Hosted operations** (catalog sync, template and system-role provisioning,
    the approved system-role upgrade, bootstrap) and **interactive account flows** (password and two-factor sign-in,
    self-service password change and reset, MFA enrollment, removal and recovery) call
    `IIamOperations.RunAsync`. That is a **thin IAM wrapper** over
    `ITransactionalExecutor.ExecuteAsync<IServiceProvider, T>` (the `TService` overload, so the
    work's services come from the scope the engine chose). They are **not** modelled as CQRS
    commands.
  - Interactive flows pass `TransactionPolicy.RequiresNew`, so they always own their transaction, and a
    `Right` from `RunAsync` means **committed**. That is the basis of "cookie only after
    commit". Hosted operations use `Required`.
  - The host's login UI calls `IIamSignInService` and `IIamAccountSelfService`, not raw
    `SignInManager`/`UserManager` writes. Raw writes are rejected by the guard.
  - Sign-in has its own commit contract (below).
- **How Identity and OpenIddict join.**
  - The coordinator begins the `DbTransaction` and attaches it to the scoped
    `IamDbContext` (`Database.UseTransaction`).
  - With `Database.CurrentTransaction` set, EF Core's `SaveChangesAsync` neither begins
    nor commits a transaction. Identity's `UserOnlyStore` (`AutoSaveChanges = true`) and
    the OpenIddict EF stores call `SaveChangesAsync`, or `ExecuteUpdate`/`ExecuteDelete`
    for revocation, on that same instance and connection. Their writes are therefore
    part of the coordinator transaction, and **only the coordinator commits**.
  - **[hyp, verified first in the identity Task]** OpenIddict EF stores open their own
    transaction only when `Database.CurrentTransaction` is null. If a store method
    commits or begins independently, the guard fails it (below). The Task then overrides
    that store method in a NEvo-derived store so that it joins the coordinator
    transaction. The boundary does not change.
- **IAM operations: the unit of audit.** Every IAM operation has two parts with different
  lifetimes:
  1. **Logical entry, allocated before enforcement.** For IAM handlers,
     `IamOperationEntryMiddleware` runs at **handler stage 150**, outside
     `PermissionEnforcement` (200), the handler transaction (300) and the handler inbox
     (400).
     - It allocates an `IamOperationEntry` in the `Items` of the **current foundation
       execution scope** (`IExecutionScopeAccessor.Current`, §2b),
       with a fresh `OperationId` (a `Guid`), the operation name, the parent entry (the
       innermost open entry, for nested in-process commands) and **captured metadata**:
       actor `SubjectRef` from the authorization frame, message id, correlation and
       causation ids, the application context, and the start time from `TimeProvider`.
     - It runs `next()` and stores the **operation's own result** in the entry:
       - a stage-200 denial becomes `Left(PermissionDenied/IdentityUnavailable)`. This works
         whether or not a message transaction is active, because the record is written
         later, outside every transaction;
       - a handler-inbox duplicate (stage 400 returns `Right` without calling the handler)
         marks the entry `Duplicate`.
     - Interactive flows and hosted operations allocate the entry inside
       `IIamOperations.RunAsync` before their own authorization checks.
  2. **Execution scope, opened only for an actual invocation.**
     `IamOperationExecutionMiddleware` runs at handler stage **460**: inside the handler
     inbox (400) and the guard (450), outside resilience (500). It runs only when the
     handler is really invoked; a duplicate never reaches it. It marks the entry
     `Invoked` and sets it as the **IAM execution item** of the current foundation scope,
     restoring the previous item afterwards. "Innermost open operation" means the nearest
     IAM execution item found walking up from `IExecutionScopeAccessor.Current`. IAM
     keeps **no execution stack of its own**. Nested in-process commands run in their own
     foundation scopes and set their own items. `RunAsync` does the same on the scope that
     `ExecuteAsync` passes to its body.
  - **Change attribution, with flush at every scope boundary.** A tracked change becomes
    attributable only when `SavingChanges` sees it. Execution scopes therefore **flush at
    every boundary** while the right scope is still current:
    - **On push** (a nested invocation starts): if `ChangeTracker.HasChanges()` (which runs
      `DetectChanges`), call `SaveChangesAsync` while the **parent** scope is still
      innermost. The parent's pending tracked changes are attributed to the parent, never
      to the child.
    - **On pop** (the invocation's body has returned): call `SaveChangesAsync` under the
      ending scope when the tracker has changes, **before** the completeness decision.
      Changes made without an explicit save are therefore attributed to their own
      invocation.
    - **During the body,** every `SaveChangesAsync`, including Identity's and OpenIddict's
      internal ones, attributes its security-managed entries to the innermost scope.
      Audit-record inserts are **not** counted as changes.
    - **Per execution,** every `ExecuteUpdate`/`ExecuteDelete` command that runs while the
      scope is innermost counts as a change (`IamCommandGuard`, below).
    - Raw SQL inside an operation is rejected.
    - After the pop flush, the tracker holds no security-managed changes. A change made
      outside any scope would reach the coordinator's checkpoint unattributed and be
      rejected there by `SavingChanges` (`IamTransactionRequiredException`).
  - **Completeness check (mutations only).** It runs after the pop flush, with the scope
    still current, for an `Invoked` entry. It uses
    `attributedChanges = tracked entries saved under this scope + DML commands executed under this scope`.
    - If `attributedChanges > 0`, the scope needs at least one success audit record
      carrying the entry's **own** `OperationId`. Without one, the result is
      `Left(IamAuditMissingException)`, and the enclosing transaction rolls back.
    - Records of other operations, including nested and parent ones, do not count.
    - Duplicates, denials, queries and no-op invocations have `attributedChanges = 0` and
      are never subject to the check.
- **Success audit, atomic.** `IIamAuditWriter.Record(IamAuditRecord)` stamps the current
  operation's `OperationId` and adds the record to the operation's own `IamDbContext`.
  - It throws `IamTransactionRequiredException` when there is no open operation or no
    coordinator transaction on `"nevo-iam"`.
  - The record is flushed before `COMMIT`. A failure of the audit insert (constraint,
    database error, injected fault) is `Left`, and the **whole** transaction rolls back:
    the IAM, Identity or OpenIddict changes together with the audit.
  - **Security events inside a committed operation.** The audit record describes the
    *security event*, not the transaction. A committed operation may record events such
    as `authentication.failed` or `account.locked-out` (outcome `Denied`) together with
    the state changes they cause, as in sign-in below. These are success-path records:
    they commit atomically with their changes.
  - No distributed transaction, compensation, outbox or asynchronous audit delivery is
    used for success audit.
- **Final outcome and failure audit.** A failure record is written only from the
  **final** outcome of the **owning boundary**: after retries, after the message
  transaction, and after commit or rollback. It is never written from a provisional
  attempt.
  - **Where: `IamOutcomeObserver`**, an `IExecutionLifecycleObserver` (§2b), in
    **`OnOperationCompletedAsync`**. The foundation calls it **exactly once per root**,
    after all retries and after every commit or rollback under the root, for message
    chains and `RunAsync` roots alike. IAM has **no** outcome middleware, attempt
    middleware, attempt-transaction middleware or `AsyncLocal` node stack. The
    foundation's `ExecutionOutcomeTree` provides:
    - the scope structure, with parallel siblings, isolated `RequiresNew` and isolated
      message boundaries, and nested in-process chains as distinct scopes;
    - each attempt's `BoundaryTransaction` and its final state;
    - **`IsSuperseded`**, true only for attempts of the **same** message chain that were
      followed by a retry, and for their subtrees.
  - **Entries.** Each `IamOperationEntry` lives in the `Items` of the foundation scope
    where it was allocated. The observer collects them by walking the tree.
  - **Final view: supersede only the joined work** (IAM rule, foundation data). The entries
    of a scope that is **not** superseded are kept. For an entry beneath a **superseded**
    attempt:
    - **discarded:** entries whose captured transaction **is** that attempt's
      `BoundaryTransaction` (the joined work, re-executed by the retry), and entries that
      never ran in a transaction (denials, duplicates, non-invoked entries, which the
      retry re-evaluates);
    - **preserved:** entries whose captured transaction is a **different** transaction,
      one that finished independently, such as `RequiresNew` or an isolated message
      boundary at any depth. Each is classified by its own transaction and its own
      `OperationId`.
    Every entry is classified **exactly once**. A re-executed child in the next attempt is
    a new operation with a new `OperationId`.
  - **Ids.** `OperationId`s are per attempt. A success record always carries the id of the
    attempt that wrote it.
  - **What an entry holds** (immutable once finalized):
    - `OperationId`, the name and the parent id;
    - the captured actor, affected subject, message, correlation and causation ids, the
      application context and the times;
    - the operation's own result (`Right`, `Left` or `Duplicate`);
    - whether it was `Invoked`;
    - for an invoked entry, a reference to the **coordinator transaction its writes ran in**
      (`ITransactionBoundary`, captured at stage 460 or in `RunAsync` from the foundation
      scope's `ActiveTransaction`). That is its own
      transaction or an enclosing one it joined. The final `State` (`Committed`,
      `RolledBack`, `CommitOutcomeUncertain`) is read from the reference at
      classification time.
  - **Classification in `IamOutcomeObserver.OnOperationCompletedAsync`.** The rules are applied **in
    order**, and the first match wins:
    | # | Entry state | Failure record |
    |---|---|---|
    | 1 | `Duplicate` (handler inbox) | none. The original delivery was already audited. |
    | 2 | Own result is `Left(PermissionDeniedException / IdentityUnavailableException)` from stage 200, so the handler was never invoked | **`Denied`**, regardless of any message transaction around it and of that transaction's state (T22). Nothing of this operation was written. |
    | 3 | Invoked, and its transaction is `CommitOutcomeUncertain` (including cancellation **during** `COMMIT`) | **`OutcomeUnknown`**, never `Failed`. The writer first looks for a success record with the entry's `OperationId` on a fresh connection. If one exists, no record is written. Otherwise it writes `OutcomeUnknown`. Nothing claims a rollback. |
    | 4 | Invoked, own result `Right`, transaction `Committed` | none (the success record committed with it) |
    | 5 | Its transaction is `RolledBack`, and the only error in the boundary's result chain is `OperationCanceledException` (cancellation **before** `COMMIT`) | none. Not a security failure; a debug log only. |
    | 6 | Invoked, transaction `RolledBack`, and its own result `Left` | **`Failed`**, with its own reason (for example `audit-write-failed`, `audit-missing`, `validation`). Confirmed not committed. |
    | 7 | Invoked, own result `Right`, transaction `RolledBack` (it joined an enclosing transaction that failed) | **`Failed`** (`rolled-back-with-enclosing`). Confirmed not committed. |
    | 8 | Not invoked, other `Left` (for example a failure at stages 150–450 other than denial), or invoked with no transaction | **`Failed`** with the error's reason |
    Rule 5 sits after rule 3, so a cancellation during `COMMIT` stays `OutcomeUnknown`.
    Rule 2 sits before all transaction rules, so a denial is `Denied` even inside a
    rolled-back message transaction.
  - **Writing.** The owner converts each classified entry of the final view (the last attempt of every boundary) into an
    immutable **`IamFailureAuditEntry`**. It holds the `OperationId`, the parent id, the
    name, the outcome, the reason code, all captured metadata and the final time. The
    owner calls `IIamFailureAuditWriter.RecordAsync(entry)` once per entry, after the
    whole boundary has completed. The writer persists **that** `OperationId` and uses it
    for the `OutcomeUnknown` lookup, so several nested entries keep distinct ids. All IAM transactions of the boundary are
    finished by then, so no second writer runs while the failed transaction still holds
    locks, which matters on SQLite.
- **Failure audit writer: an audit-only unit of work.** `IIamFailureAuditWriter.RecordAsync`:
  - **Fresh unit of work.** It creates a **new DI scope** with a fresh `IamDbContext`
    and its own connection, and runs its own coordinator transaction on `"nevo-iam"` in
    **`IamTransactionMode.AuditOnly`**.
  - **What audit-only mode allows.** The guard permits **only** `Added` audit entities
    with outcome `Denied`, `Failed` or `OutcomeUnknown`. Any other entity, any
    `Modified`/`Deleted` entry, any `ExecuteUpdate`/`ExecuteDelete` or raw SQL throws
    `IamTransactionGuaranteeException`. Management writes are therefore impossible in
    this mode.
  - **No recursion.** Audit-only transactions open no IAM operation, skip the
    completeness check and are never classified by the outcome observer. Their own failure never
    triggers another audit record.
  - **Input.** The record is built only from the finalized `IamFailureAuditEntry`. The
    writer needs no open operation or ambient context. It
    never touches the failed operation's context, tracked entities or transaction.
  - **Timeout.** It uses a bounded timeout (`IamOptions.FailureAuditTimeout`, default
    10 s), not the caller's token.
  - **If the write fails,** the failure is observable:
    - an `Error` log with the operation, `OperationId`, subject and correlation id;
    - the counter `nevo.iam.audit.failure_write_errors`;
    - the health check `nevo-iam-audit` reports `Degraded`.
    The caller still receives the **original `Left`, unchanged**. A failed security
    operation never becomes a success.
- **Sign-in commit contract (`IIamSignInService`).** Every sign-in attempt is one IAM
  operation in one coordinator transaction. Authentication state is changed and audited
  **inside** the transaction. The cookie or session is issued **only after a confirmed
  commit**.
  1. **Wrong password, or a wrong 2FA code.**
     - In the transaction: increment `AccessFailedCount`. When the threshold is reached,
       set `LockoutEnd` and reset the counter (Identity's rules).
     - Record `authentication.failed` (`Denied`), plus `account.locked-out` when the
       lockout transition happens, both with this `OperationId`.
     - Commit, then return `Right(Failed)` or `Right(LockedOut)`. **No cookie or
       session.** Authentication stays denied, while the counter and lockout transition
       persist with their audit, atomically.
  2. **Account already locked out, or not allowed (deactivated, unconfirmed).** No account
     state changes. Record `authentication.rejected` (`Denied`, reason), commit, and
     return `Right(LockedOut)` or `Right(NotAllowed)`. No cookie.
  3. **Correct password.**
     - **No second factor required:** in the transaction, reset `AccessFailedCount` and record
       `authentication.succeeded`, then commit. In the other two cases the counter is **not**
       reset (DEC-30). Only
       when the coordinator reports `Committed` does the service call
       `SignInManager.SignInWithClaimsAsync`. That issues the **application** cookie
       (`IdentityConstants.ApplicationScheme`). It returns `Right(Succeeded)`.
     - **Enrollment required** (a privileged account without MFA, outside Development):
       record `authentication.mfa-enrollment-required` and commit. After `Committed`, issue
       **only** the enrollment cookie (§7f) and return `Right(MfaEnrollmentRequired)`.
     - **Second factor required** (MFA enabled, which is mandatory for privileged accounts
       outside Development):
       - record `authentication.mfa-required` and commit;
       - after `Committed`, issue **only** the short-lived two-factor challenge: a sign-in
         to `IdentityConstants.TwoFactorUserIdScheme` that carries the user id. It expires
         after 5 minutes (`IamIdentityOptions.TwoFactorChallengeLifetime`), is
         `HttpOnly`, `Secure` and `SameSite=Strict`, and has no application claims;
       - **never** call `SignInWithClaimsAsync` or write the application scheme at this
         step;
       - return `Right(RequiresTwoFactor)`. This is a **challenge transition, not a
         failure**: the UI shows the second-factor page. It can be returned only after a
         correct password, so it reveals nothing to a caller who does not know the
         password.
       Application authentication, the OpenIddict authorize endpoint and every
       `[Authorize]` endpoint ignore the two-factor scheme: it authenticates nothing.
     - **Second step, `TwoFactorSignInAsync(code)`:** a separate IAM operation and
       transaction.
       - Missing or expired challenge: no state change; record `authentication.rejected`
         (`no-two-factor-challenge`); return `Right(Failed)`.
       - Wrong code: as in step 1, the counter, lockout and `authentication.failed`
         commit; return `Right(Failed)` or `Right(LockedOut)`. No application cookie.
       - Valid code: reset the counter, record `authentication.succeeded` (`mfa`) and
         commit. Only after `Committed`, sign out of `TwoFactorUserIdScheme` and call
         `SignInWithClaimsAsync` (application scheme, with an `amr` claim of `mfa`).
         Return `Right(Succeeded)`.
       - "Remember this browser" (`TwoFactorRememberMeScheme`) is not offered in this
         delivery.
  4. **Any failure of the transaction** (audit insert, state change, checkpoint,
     `CommitOutcomeUncertain`, cancellation) returns `Left`. **No cookie or session is
     written.** For an uncertain commit, a cookie that was never issued means no usable
     session: at worst a counter reset committed without a session. The outcome observer's rules
     classify the result as `Failed` or `OutcomeUnknown`, and the failure writer records
     it.
  5. **UI contract for `IamSignInResult`:**
     | Result | Host UI |
     |---|---|
     | `Succeeded` | Redirect to the return URL. The application cookie is set. |
     | `RequiresTwoFactor` | **Show the second-factor page.** The challenge cookie is set. The page posts the code to `TwoFactorSignInAsync`. |
     | `MfaEnrollmentRequired` | **Show the enrollment page.** Only the enrollment cookie is set. The page posts the authorization code to `BeginMfaEnrollmentAsync`, then the first code of the new authenticator to `CompleteMfaEnrollmentAsync`. Then the user signs in again. |
     | `Failed`, `LockedOut`, `NotAllowed`, or any `Left` | The same generic "sign-in failed" response, so there is no account enumeration. |
     On the second-factor page, `TwoFactorSignInAsync` returns `Succeeded` (redirect), or
     a failure result or `Left` (the same generic failure, on the second-factor page while
     the challenge is valid, otherwise back to the password page). The reference example's
     minimal login UI implements exactly this table.

  **The same rule applies to every interactive flow that issues or refreshes a session or a challenge**
  (2FA completion, a password change that refreshes the sign-in): cookies are written
  after a confirmed commit, never inside the transaction.
- **Interaction with business transactions.**
  - An IAM command dispatched in-process while a transaction on another store is active
    cannot join it: the coordinator allows one local transaction per scope and rejects
    cross-store enlistment. It returns `Left(EfTransactionGuaranteeException)` before any
    IAM write.
  - IAM and business changes are never atomic with each other. Embedded hosts dispatch
    IAM commands as their own messages. This is documented.
  - An inbox in a separate business database takes no part in an IAM transaction, so IAM commands are not
    deduplicated there (§7g, DEC-35).
- **Execution-time guard (`IamTransactionGuard`, EF interceptors on `IamDbContext`).** For
  guarantees that startup cannot see, the guard rejects the operation **before any
  security-sensitive state is committed**:
  - **`SavingChanges`.** Pending changes to *security-managed* entities with no active
    coordinator transaction on `"nevo-iam"` throw `IamTransactionRequiredException`
    before any SQL. Security-managed entities are the IAM management, audit and Identity
    user, claim, login and token entities, and the OpenIddict application and scope
    entities.
  - **Protocol scope (exempt runtime protocol state).**
    - **Where it applies.** `MapNevoIamIdentity` wraps the OpenIddict endpoints
      (authorize, token, logout, introspection, revocation) and NEvo's token-pruning hosted
      service in an `IamProtocolScope` (an `AsyncLocal` flag).
    - **`SaveChanges`.** Inside the scope it may write only OpenIddict token and
      authorization entities (issuance, redemption, rotation).
    - **Bulk DML needs more than the scope.** The scope alone does **not** allow
      `ExecuteUpdate`/`ExecuteDelete`. Bulk DML is allowed only for the **supported store
      operations**, bound to their targets:
      - `IamOpenIddictTokenStore` and `IamOpenIddictAuthorizationStore` derive from the
        OpenIddict EF Core stores and **override every store method that issues bulk
        DML**: `PruneAsync` and the bulk revocation methods. Each override runs NEvo's own
        `ExecuteUpdate`/`ExecuteDelete` query.
      - Each such query carries a constant tag,
        `TagWith("nevo-iam:protocol:<operation>:<table>")`, for example
        `nevo-iam:protocol:token-revoke:OpenIddictTokens`.
      - Around exactly that one call, the override opens an internal
        `IamProtocolOperation(operation, table)` (`AsyncLocal`) that permits **one**
        command execution.
    - **Per-execution check.** EF renders the tag as a leading SQL comment, and the tag is
      part of the compiled query, so it is present on every execution, async or sync,
      including query-cache hits. `IamCommandGuard` allows a protocol bulk command only
      when **all** of these hold:
      - an `IamProtocolOperation` is active;
      - its permit has not been used;
      - the command text starts with exactly that operation's tag.
      Anything else under protocol scope is rejected before SQL: an untagged update, a
      mismatched tag, a second command, or an update or delete of Identity users, IAM
      roles or any other entity. `IamProtocolOperation` is internal, so application code
      cannot open it.
    - **[hyp, verified first in the identity Task]** The overridden methods are all the
      OpenIddict EF store methods that issue bulk DML in the pinned version. The Task runs
      OpenIddict's store operations and the protocol flows under the guard; any
      un-overridden bulk command is rejected and fails the test, which keeps the list
      complete.
    - **Administrative revocation** is a management command and runs inside an operation.
    - **Pruning.** OpenIddict's own Quartz pruning integration is not supported (rejected
      configuration 2).
  - **Audit-only mode** (failure writer): only `Added` failure-outcome audit entities;
    everything else throws `IamTransactionGuaranteeException` (see above).
  - **Per-execution command enforcement (`IamCommandGuard`, a `DbCommandInterceptor`).**
    - **Where it runs.** `NonQueryExecuting`, `ReaderExecuting` and `ScalarExecuting`
      fire for **every execution** of a command, including executions of a query that
      was compiled earlier and is served from EF's query cache. That differs from
      compile-time hooks such as `IQueryExpressionInterceptor`, which this design does
      **not** use.
    - **What it reads.** The interceptor uses `CommandEventData.CommandSource`, so it
      does not need to parse SQL. Unknown sources are treated as DML.
    - **Rules, checked before the command is sent:**
      | Source | Audit-only mode | Inside an execution scope | Protocol scope, matching `IamProtocolOperation` + tag (one execution) | Protocol scope otherwise | Neither |
      |---|---|---|---|---|---|
      | `ExecuteUpdate` / `ExecuteDelete` | reject | allowed; **attributed as a change** of the innermost operation | allowed | **reject** | reject |
      | `ExecuteSqlRaw` / `FromSqlQuery` / unknown non-query | reject | reject | reject | reject | reject |
      | `SaveChanges` | governed by `SavingChanges` (above) | | | | |
      | `LinqQuery` (reads) and `Migrations` | allowed | allowed | allowed | allowed | allowed |
      A rejection throws `IamTransactionGuaranteeException` (in audit-only mode, inside an
      operation or under protocol scope) or `IamTransactionRequiredException`
      (neither). Nothing is executed.
    - **[hyp, verified first in the store Task]** EF Core 10 reports `ExecuteUpdate`/
      `ExecuteDelete` through a distinct `CommandSource` on every execution. If it does
      not, the guard tags those statements at compile time with a SQL comment marker and
      checks the marker per execution in the same interceptor. The rules do not change.
  - **`SavingChanges` attribution:** security-managed entries are attributed to the
    innermost open execution scope. Such entries inside a coordinator transaction, with
    no open scope and outside protocol scope, throw `IamTransactionRequiredException`.
  - **`TransactionStarting` / `TransactionCommitting`.** Any begin or commit on
    `IamDbContext` that the coordinator did not issue while it owns a transaction throws
    `IamTransactionGuaranteeException`. The coordinator flags its own commit for the
    scope. The operation then fails and rolls back.

**Rejected configurations.** These are checked by `ValidateOnStart` and an IAM startup
validator. The validator creates one scope and one `IamDbContext` and does no I/O. Each
failure throws `IamPersistenceConfigurationException`, and the host does not start.

| # | Configuration | Detection |
|---|---|---|
| 1 | Identity stores registered against another persistence boundary, for example `AddEntityFrameworkStores<OtherDbContext>()` or a custom `IUserStore<IamUser>` | Every Identity store service descriptor must be NEvo's `IamDbContext`-bound registration |
| 2 | OpenIddict core stores on another context or a non-EF store, or OpenIddict's Quartz integration registered (pruning must run inside NEvo's protocol scope) | `OpenIddictEntityFrameworkCoreOptions.DbContextType == typeof(IamDbContext)`, with exactly NEvo's store descriptors |
| 3 | `IamDbContext` missing, registered twice, not `Scoped`, or not enlisted under `"nevo-iam"` | Service descriptors plus the store registry. Two resolutions in one scope must return the same instance, and it must be enlisted |
| 4 | Independent connection or transaction ownership: another DbContext or a shared-connection factory registered under `"nevo-iam"`, or an IAM handler with `[Transactional]` on a different store key | Store registry contents, and a reflection pass over the IAM handlers |
| 5 | A replaced or decorated `IIamAuditWriter` or `IIamFailureAuditWriter` (the current delivery supports only the built-in writers, which participate as specified) | Only NEvo's descriptors are allowed |
| 6 | Non-relational or otherwise unsupported persistence, for example InMemory | `IamDbContext.Database.IsRelational()` must be true |
| 7 | Conflicting store registrations: `IamDbContext` options replaced after `UseDbContext`, or two `UseDbContext` calls | Builder state plus descriptor count |

Alternatives, such as other persistence implementations or several DbContexts explicitly
sharing one connection and transaction, are **not** extension points of this delivery.
They may come in a later Specification.

**Failure semantics.**

| Situation | Result for the caller | Audit |
|---|---|---|
| Identity, OpenIddict or IAM state change fails before `COMMIT` | `Left`; the whole transaction rolled back (including already-flushed rows and success records) | `Failed`, written after the boundary |
| Success audit insert fails | `Left`; rolled back | `Failed` (`audit-write-failed`) |
| Changes without a success record of the same `OperationId` | `Left(IamAuditMissingException)`; rolled back | `Failed` (`audit-missing`) |
| `COMMIT` fails or is cancelled while in flight | `Left(EfTransactionCommitOutcomeUncertainException)`; no cookie or session | `OutcomeUnknown`, unless the success record is found, then none |
| A retry attempt fails and a later attempt commits | `Right` | none for the superseded attempt |
| Wrong password or 2FA code, lockout transition | `Right(Failed / LockedOut)`; counter and lockout committed; no cookie | `authentication.failed` / `account.locked-out` (`Denied`), committed with the change |
| Security-managed `SaveChanges` or bulk DML without an open operation and coordinator transaction | throws `IamTransactionRequiredException` before SQL | none (programmer or configuration error) |
| A store begins or commits on its own, or raw SQL inside an operation | `IamTransactionGuaranteeException`; rolled back | `Failed` |
| IAM command inside another store's transaction | `Left(EfTransactionGuaranteeException)` before any IAM write | `Failed` |
| Failure audit write fails | Original `Left` returned unchanged, plus Error log, counter and `Degraded` health | none (no recursion) |
| Cancellation before `COMMIT` | `Left(OperationCanceledException)`; rolled back | none |

**Relational verification** uses the supported implementation with real transactions: a
SQLite **file** database (real connections, locks and transactions; not InMemory) through
the full DI composition. "Fresh scope" means a new DI scope with a new `IamDbContext`.

| # | Test | Expected |
|---|---|---|
| T1 | Create a user and reset a password (Identity) | The user and the success audit records are visible from a fresh scope |
| T2 | Register an OAuth client and rotate its secret (OpenIddict) | The application row and the success audit records are visible from a fresh scope |
| T3 | Identity change with a faulting success-audit insert (an interceptor throws on the audit `INSERT`) | `Left`. From a fresh scope: no user, or the old password hash; no success record |
| T4 | OAuth client change with a faulting success-audit insert | `Left`. From a fresh scope: no application, or the old redirect URIs and secret; no success record |
| T5 | T3 and T4, checked through a **new service provider scope and a new `IamDbContext`** | Nothing rolled back is visible |
| T6 | A denied management command, a failed login, and T3/T4 | Each failure audit record exists in a fresh scope after the rollback. The failed context's tracked entities are not persisted |
| T7 | Configurations 1–7 of the table above | Each fails startup with `IamPersistenceConfigurationException`, naming the cause |
| T8 | **Inner `SaveChangesAsync` calls inside one operation** (interpretation of the owner's truncated item 8: Identity and OpenIddict internal saves must not commit independently) | A `DbTransactionInterceptor` records **exactly one `COMMIT`** per operation, issued by the coordinator after the audit insert. A fault injected after Identity's and OpenIddict's inner `SaveChangesAsync` leaves nothing visible from a fresh scope |
| T9 | Raw `UserManager.UpdateAsync` outside the runner; a store-initiated `BeginTransaction` or `Commit` | `IamTransactionRequiredException` or `IamTransactionGuaranteeException`, with nothing committed. OpenIddict token issuance and pruning still work outside the coordinator |
| T10 | The failure audit store is unavailable (its interceptor faults) for a denied command | The caller gets the original `Left(PermissionDenied)` (403). The Error log, the counter and `Degraded` health are observed |
| T11 | An IAM command dispatched inside a business-store transaction | `Left(EfTransactionGuaranteeException)`, with no IAM row |
| T12 | A missing success audit (a test handler changes a role without recording) | `Left(IamAuditMissingException)`, with nothing committed |
| T13 | **Already-flushed write, then failure:** a handler saves a role change (flushed by `SaveChangesAsync`), then its success-audit insert faults | Fresh scope: no role change and no success record. Exactly one `Failed` record (`audit-write-failed`), written after the boundary; an interceptor confirms it was written after the `ROLLBACK` |
| T14 | **Retry:** the first attempt fails with a transient fault after flushing (`TransactionRetry`), the second commits | `Right`. Fresh scope: the change and one success record. **No** failure record for the first attempt |
| T15 | **Commit fault:** the `COMMIT` command throws, via a `DbTransactionInterceptor` that commits and then throws, and also via one that throws without committing. A variant cancels the token during `COMMIT` | `Left(EfTransactionCommitOutcomeUncertainException)`. Committed variant: the success record is found and no failure record is written. Not-committed variant: one `OutcomeUnknown` record with the `OperationId`. No record anywhere says `Failed` or "rolled back" |
| T16 | **Nested and joined:** an IAM command dispatches a second IAM command in-process (joined), and the inner one fails | Exactly one failure record per failed operation, each written once by `IamOutcomeObserver` for the root. The outer operation is recorded as `Failed` (`rolled-back-with-enclosing` for a successful inner operation rolled back with it). Each operation's success record carries its own `OperationId`. An outer success record does not satisfy an inner operation's completeness check |
| T17 | **Unrelated record cannot mask:** an operation records an audit for another `OperationId` only, and an OpenIddict revocation through `ExecuteUpdate` without its own record | Both → `Left(IamAuditMissingException)`, rolled back |
| T18 | **Failure-only persistence:** the failure writer persists a `Denied` record while the failed operation's transaction was rolled back. In audit-only mode, an attempt to add a role, modify an audit record or run `ExecuteDelete` throws `IamTransactionGuaranteeException`. A faulting audit-only insert produces no second record | Fresh scope: exactly the failure record, and no other change |
| T19 | **Lockout:** wrong password N times, each in a **new scope** with a new `IamDbContext` and a new HTTP context | Each attempt `Right(Failed)`, with the counter persisted and visible in a fresh scope. The Nth attempt is `Right(LockedOut)` with `LockoutEnd` set, and records `authentication.failed` ×N plus `account.locked-out` ×1. No response carries an authentication cookie. A correct password while locked → `Right(LockedOut)` and `authentication.rejected` |
| T21 | **Warm query cache:** the identical `ExecuteDelete` expression (same shape and parameters) runs first inside an operation, where it is allowed, attributed and audited. It then runs in audit-only mode and outside any scope. The cache is warm: a second identical execution inside the operation shows no recompilation (a compilation-count diagnostic) | Both later executions are rejected **before SQL**: a command-log spy at the lowest interceptor order records no `DELETE`, and the rows still exist in a fresh scope. The same holds for `ExecuteUpdate` |
| T22 | **Stage-200 denial with a message transaction enabled:** an IAM command whose message boundary opened a transaction on `"nevo-iam"` is denied at handler stage 200 | `Left(PermissionDenied)` (403). The message transaction rolls back. Exactly one `Denied` failure record with the entry's `OperationId`, actor and correlation id, visible in a fresh scope and written after the `ROLLBACK`. No `IamAuditMissingException` |
| T23 | **Handler-inbox duplicate with a transaction enabled:** the same IAM command is delivered twice, and the second delivery hits the handler inbox (400) | Second delivery `Right`, without invoking the handler. No completeness failure, no success record and no failure record for the duplicate. Exactly one success record from the first delivery |
| T24 | **Retry with nested operations:** outer IAM command A dispatches inner B in-process (joined). Attempt 1 fails transiently after both flushed. Attempt 2 commits | `Right`. Fresh scope: A's and B's success records each carry attempt 2's distinct `OperationId`s. **No** failure records from attempt 1 (its collection was discarded). Variant, retries exhausted: exactly one `Failed` record each for A and B from the **last** attempt, with distinct ids and the parent link B → A |
| T25 | **Uncertain-commit reconciliation by id**, for the T15 variants with nested A and B: the failure writer runs in a **fresh scope** with a new `IamDbContext` and connection | Committed variant: success records with A's and B's `OperationId`s are found, and no failure record is written. Not-committed variant: two `OutcomeUnknown` records, one per id. In both, the persisted ids equal the entries' ids |
| T26 | **MFA two-step:** an MFA-enabled account signs in with a correct password | `Right(RequiresTwoFactor)`. The response sets **only** the `Identity.TwoFactorUserId` cookie, never `Identity.Application`. A follow-up request with it is **unauthenticated** at an `[Authorize]` endpoint and at the OpenIddict authorize endpoint. Wrong code: `Right(Failed)`, no application cookie, the counter persisted. Expired challenge (fake time after 5 min): `Right(Failed)` with `no-two-factor-challenge`. Valid code with an injected commit fault: `Left`, no application cookie. Valid code with a commit: the application cookie (with `amr=mfa`) is issued and the challenge cookie is cleared. **Host UI end-to-end** (the reference example's login UI over `WebApplicationFactory`): posting the correct password renders the second-factor page, not the generic failure. Posting the valid TOTP code (fake `TimeProvider`) redirects to the return URL, and the next request is authenticated. A wrong password renders the generic failure page, the same as an unknown user. **Enrollment:** a privileged account without MFA gets `Right(MfaEnrollmentRequired)` and only the enrollment cookie, which is unauthenticated at an `[Authorize]` endpoint and at the authorize endpoint. The UI shows the enrollment page. Counter and recovery: H1, H2 and H10–H14 (§7f) |
| T27 | **Tracked mutation without an explicit save:** a handler modifies a tracked role and returns `Right` without calling `SaveChangesAsync`, (a) after recording its audit, (b) without one | (a) Committed. Fresh scope: the change plus one success record with the entry's id. (b) `Left(IamAuditMissingException)`, rolled back. Fresh scope: no change |
| T28 | **Nested tracked mutations:** outer A modifies a role without saving, then dispatches inner B in-process. B modifies a grant without saving and records its own audit. A records **no** audit. Variant: A audits and B does not | A's change is flushed on B's push and attributed to A, so A fails with `IamAuditMissingException`. B's record does not satisfy A, and everything rolls back. In the variant, B fails (`audit-missing`), and A's record does not mask it |
| T29 | **Parallel siblings and `RequiresNew`:** an event with two IAM handlers under parallel processing: one succeeds, one fails. Separately, an outer command C runs a `RequiresNew` IAM child R, which commits; then C fails and rolls back | Siblings: the success committed, and exactly one `Failed` record for the failing sibling (the sibling is not dropped). R: its change and success record persist, with **no** failure record for R (rule 4). C gets one `Failed` record. Nothing is superseded. With message retry on C, only C's earlier attempts are discarded; R's committed change from attempt 1 remains |
| T31 | **Parent retry with an independent failed child:** command P (message transaction on `"nevo-iam"`, retry enabled) runs, in attempt 1, a `RequiresNew` IAM child K whose success-audit insert faults (injected once), so K rolls back. P handles K's `Left` and continues, then fails with an **unrelated transient** error after flushing its own change. Attempt 2 re-runs K (succeeds) and P commits. Variant: in attempt 1, K's `COMMIT` is uncertain (both T15 variants) | `Right`. Fresh scope: exactly **one** `Failed` record for attempt 1's K (`audit-write-failed`, its own `OperationId`), and no record for attempt 1's P or for joined work. Attempt 2's K and P each have their success records with new ids. Variant: one `OutcomeUnknown` record with attempt 1's K id if its success record is absent, none if present. Exactly once in every case |
| T30 | **Protocol DML binding:** inside one `IamProtocolScope` (a token-endpoint request), the NEvo token-revoke override runs its tagged `ExecuteUpdate`, and a test OpenIddict server event handler then runs an `ExecuteUpdate` on Identity users (and one on `OpenIddictTokens` without the operation scope). Each is executed twice, async, with a warm cache | The tagged token revocation runs once per permit. The user update and the untagged token update are rejected **before SQL** every time: a command spy records none, and the rows are unchanged in a fresh scope. A second command under a used permit is rejected |
| T20 | **Successful sign-in with an audit fault, and with a commit fault (both T15 variants)** | `Left`. No `Set-Cookie` for the auth or 2FA cookie. A follow-up request with the response cookies is unauthenticated. Audit fault: `AccessFailedCount` unchanged in a fresh scope |

**Task impact** (applied by the breakdown step):
- **New framework Task `transactional-execution-foundation`**, ordered **before**
  `iam-persistence-boundary`, with no IAM dependency. It creates `NEvo.Transactions`,
  moves the types, the policy (`TransactionPolicy`), the shared defaults, the runner and
  the retry loop into one engine (§2b), replaces the per-message transaction feature with
  the single ambient holder, turns the Messaging transaction and retry middlewares into
  adapters, moves `EfTransactionProvider` to `NEvo.EntityFramework`, adds
  the execution scope tree and the lifecycle observer, updates all repository references
  (including `NEvo.Messaging.Authorization` and the examples), and covers F1–F10. The
  usage examples become documentation samples.
- **Role concurrency (DEC-25): one new small Task `iam-role-concurrency`**, directly after
  `iam-management-commands` (finished) and **before every other open IAM Task**, because it
  closes a security gap in finished code:
  - `RoleEntity.Revision`, `RoleRevision`, `IamConcurrencyConflictException`, and their use
    in `AssignRole`, `RolePermissionChange` and `IamBootstrap`;
  - tests C1–C8, the SQL Server test setup and the CI service container (§7d);
  - the documentation rows marked §7d below.
- **Startup (DEC-26, DEC-27, §7e): two new small Tasks**, after `iam-role-concurrency`, whose
  revision, public exception and SQL Server test setup they use:
  1. `iam-startup-sync`: the bounded repeat of the synchronization, the catalog concurrency
     tokens, the separate audit save, and tests S1–S4;
  2. `iam-system-role-upgrade`, after it: the option, the step, the proposal status token, and
     tests U1–U8. Ordered **before `identity-management-ops`**, whose text then uses this
     mechanism instead of documenting the limitation, and tests the upgrade with the real
     permissions of `NEvo.Iam.Identity`.

  Both come before `reference-example-complete`. `iam-role-concurrency` takes the corrected C4 and
  synchronization text of §7d. The documentation rows marked §7e below belong to these Tasks.
- **Identity hardening (DEC-30 to DEC-33, §7f): three new Tasks.** All come after
  `identity-management-ops` (finished) and **before `reference-example-complete`**, whose bearer
  API needs `amr` and whose hosts configure trusted redirect URIs, and before
  `docs-auth-iam-complete`:
  1. `iam-mfa-enforcement`, first, because it closes a gap in finished code: `IamMfaRule`, the
     filter in `IamAccessProvider`, the startup check, `amr` in the access token, the periodic
     session rule, and tests H3 and H15–H18. Existing tests that act as a user without claims
     get an identity with `amr=mfa` through their shared helpers;
  2. `identity-mfa-recovery`, after it: the counter reset, the hashed code store in place of the
     token provider, `IssueMfaEnrollmentCode` with its endpoint, tests H1, H2 and H10–H14.
     DEC-29 is already implemented;
  3. `identity-redirect-trust`, after 1: the option and its startup validation, `RedirectTrust` in
     the client writes, the validation event handlers and the token exchange, tests H4–H9, and the
     existing test hosts and example client configuration that need the list.
- **Local-role restrictions (DEC-34): one new small Task `local-role-restrictions`**, with no
  dependency on the others: the check in `LocalRolesBuilder.Build()`, the diagnostic in strict and
  normal startup, and `NEvo.Authorization.md`. Tests: `Assign` and `BindConfiguration` with a
  permission the role does not grant; `AssignFromClaim` with two roles of which one grants the
  permission (both roles work, the restriction applies to the one, strict startup passes) and with
  a permission no role grants (nothing granted, strict startup fails, normal startup logs one
  Warning). It also adds the missing `NEvo.Iam` test that a system-role upgrade whose attempts are
  exhausted fails the start with the documented message (§7e, note 7b726663).
- **Follow-ups from the Task reviews (§7g): one new small Task `iam-review-followups`**, after all
  finished Tasks. It is the only code left in this Specification.
- **Vulnerable example packages:** `reference-example-complete` updates the two packages named in
  `decisions.md` (deferred list).
- **Effective access (DEC-23): one new small Task `iam-effective-access`**, after
  `iam-role-concurrency` (same handlers) and before `identity-sign-in-mfa`, which uses the
  component for the MFA rule. It is an internal refactoring with no behaviour change:
  - `IamEffectiveAccess` and its use on every §7c path, and the removal of the direct
    `GrantNormalizer` calls and of `StoredAccess.ToSource()`;
  - explicit constraint kinds that fail closed, in `NEvo.Authorization` and `NEvo.Iam`;
  - tests E1–E5, and the computation section of `NEvo.Iam.md`.

  `identity-sign-in-mfa` changes its MFA rule text from "any `iam.*` grant, resolved
  through `IamAccessProvider`" to the §7c wording, and depends on the new Task.
- **Trusted context and extension direction (DEC-24, §8a, §9):** no implementation Task.
  `docs-auth-iam-complete` adds `docs/development/iam-extensibility.md` and replaces its
  "tenancy" design note with §8a.
- **Audit extraction (DEC-22):** the new Tasks `audit-foundation` and `iam-on-audit`, and
  the dependency and text changes, are listed in `audit.md` §12.
- **Consumer-API refinement (DEC-21), applied by the breakdown step:**
  - `authorized-query-core`: typed operators as `Then` steps, `AuthorizedOrderedQuery<T>`,
    `PermissionRequest.Query`/`IsAllowedAsync`, `Option` terminals (`FirstOrNone`,
    `SingleOrNone`, `Min`/`Max`/`Average`), and §3b step 21;
  - `authorization-ef-executor`: `AsNoTracking`/`Include` recipe extensions;
  - `authorization-frames-and-point-checks`: the request-bound frame rule;
  - `NEvo.Core` `RequireSome` overload (with the first Task that needs it);
  - `*.Extensibility` namespaces (each owning Task);
  - the transaction framework Task: the closure and service-resolved rules (F6) and the
    samples project (F11);
  - `document-authorization-and-iam`: docs built from the samples. Docs:
  `transaction-model.md`, `package-boundaries.md`, `extension-points.md`, and the new
  `NEvo.Transactions.md`.
- **`iam-persistence-boundary` (rework):**
  - depends on the framework Task;
  - `IIamOperations` becomes a thin wrapper over `ITransactionalExecutor`;
  - the stage-350, 410 and 510 middlewares and `IamOutcomeCollector` are removed, and
    replaced by `IamOutcomeObserver` and entries kept in foundation scope `Items`;
  - it keeps the stage-150 and stage-460 middlewares, attribution, the completeness check,
    the classifier, the writers and the guards;
  - tests T13–T15, T17, T18, T21, T24, T25, T27–T29 and T31, now on the foundation tree.
- **The store, catalog, management and bootstrap, sign-in and account-management Tasks**
  depend on the reworked boundary Task. Their use of `IIamOperations` barely changes
  (the signature only gains an optional `TransactionPolicy` parameter, and `IamOperationContext` exposes the scope's `Services`; interactive flows pass `TransactionPolicy.RequiresNew`). Interactive and hosted flows stay non-CQRS.
- **The other assignments are unchanged:**
  - the store Task: `IamDbContext` composition, registration, guards, audit writers,
    rejected configurations 3–7, T7 for those rows, and T12;
  - the Identity/OpenIddict Task: contributors, store registration, the `[hyp]` check,
    rows 1–2, T2, T4, T8–T9, the derived OpenIddict stores and T30;
  - the account-management and sign-in Tasks: T1, T3, T5, T6, T10, T19, T20 and T26;
  - the management and bootstrap Task: the stage-150 and stage-460 middlewares, the
    bootstrap failure audit, T11, T16, T22 and T23.

### 7c. Effective access: one computation in NEvo.Iam (owner decision f077bc80 on d3fdce5b, DEC-23)

**Problem.** Enforcement reads grants through `IamAccessProvider` and the framework's
`GrantNormalizer`. `AssignRole`, `GrantPermission`, `RolePermissionChange` and
`GetSubjectAccess` each build an `AccessSource` themselves and call `GrantNormalizer`
directly. The results agree today, because nothing expands access. A later expansion
(inherited roles, a department and its sub-units) added to one path would be missed by the
others: inspection would report wrong access, and anti-escalation could accept too much.

**Component.** One internal static class, `NEvo.Iam.Management.IamEffectiveAccess`,
replaces those four constructions and `StoredAccess.ToSource()`:

```csharp
internal static class IamEffectiveAccess
{
    // Persisted access of one subject: the stored rows and their composed source.
    public static Task<SubjectAccess> ReadSubjectAsync(IamDbContext db, string kind, string id, CancellationToken cancellationToken);

    // Candidate access: what a change would add.
    public static AccessSource OfAssignment(RoleAssignment candidate, IReadOnlyCollection<PermissionId> rolePermissions);
    public static AccessSource OfGrant(Grant candidate);
    public static Task<AccessSource> OfRoleAdditionsAsync(IamDbContext db, string roleId, IReadOnlyCollection<PermissionId> added, CancellationToken cancellationToken);

    // The only GrantNormalizer call in NEvo.Iam.
    public static NormalizationResult Evaluate(AccessSource composed, IPermissionRegistry registry);
}

internal sealed record SubjectAccess(StoredAccess Stored, AccessSource Source);
```

Every `AccessSource` above is built by one private step, `Compose(roles, assignments,
directGrants)`. **That step is the only place where NEvo.Iam may ever expand access.**

| Path | Uses |
|---|---|
| Enforcement: `IamAccessProvider` | `ReadSubjectAsync(...).Source`, on its read-only context, then `WithoutManagement` for an identity without MFA (§7f, DEC-31). The framework then normalizes it with the same `GrantNormalizer` and logs the diagnostics (§4) |
| Inspection: `GetSubjectAccess` | `ReadSubjectAsync`, then `Evaluate` for the effective grants; `Stored` for the assignments and direct grants |
| `AssignRole` | `OfAssignment`, then `Evaluate`, then `EnsureCoveredAsync` |
| `GrantPermission` | `OfGrant`, then `Evaluate`, then `EnsureCoveredAsync` |
| Role edits and template proposals: `RolePermissionChange` | `OfRoleAdditionsAsync` (it loads the affected assignments), then `Evaluate`, then `EnsureCoveredAsync` |
| MFA rule of §7a (`identity-sign-in-mfa`) | `ReadSubjectAsync` and `Evaluate`, then `IamDefinitions.IsManagementPermission` on the effective grants, never an id prefix |

- **The actor's side** of anti-escalation stays the frame snapshot, through `IAuthorizer`.
  It comes from the same component through the provider.
- **What stays in the handlers:** resolving role permissions against the catalog (fail
  closed), DEC-03/DEC-04 validation, and which diagnostics reject a write. Each handler
  keeps its current rejection rules.
- **`CreateRole` and bootstrap do not use it.** A new role has no assignee, so it gives
  nobody access; the "actor holds each permission" check applies. Bootstrap is
  host-controlled and has no anti-escalation (DEC-17).
- **No public contract and no behaviour change** in this step. DEC-31 later makes the constructor
  of `IamAccessProvider` internal, so that no provider exists without the MFA rule. There is no expansion hook and no new registration. The component becomes a
  service with contributors only when a later Specification brings a real expansion.

**Invariants.** They hold today, and they define when a candidate may be evaluated alone:
1. **Same semantics.** For any stored state, the grants enforcement uses, the grants
   `GetSubjectAccess` reports and `Evaluate(ReadSubjectAsync)` are equal. One exception:
   enforcement withholds the management permissions from an identity without MFA (§7f). It only
   removes, it depends on the identity and not on stored state, and inspection still shows them.
2. **Candidate equals result.** The grants evaluated for a change are exactly the
   effective grants the subject gains once it commits.
3. **Additive and monotone.** The effective access of a union of elements is the union of
   their effective access, and adding an element never removes a grant. This is why
   checking the candidate alone is sufficient, and why a revocation needs no coverage check.

**Rule for future expansion.** A mechanism that breaks invariant 3 (a rule that depends on
several assignments, an exclusion or a deny) must not reuse the candidate-only check. It
compares the **complete effective access of every affected principal before and after the
change**, for revocations too, and requires the actor to cover everything gained.

**Unknown constraint kinds fail closed.** `ScopeConstraint` has two kinds, `Values` and
`Unrestricted`. Four places treat "not `Values`" as unrestricted: `PredicateComposer`, the
validation step of `GrantNormalizer`, `ScopeJson.ToWire` and `IamReadSide.ToDto`. A later
kind for hierarchies or large sets would silently become unrestricted access there. Each
place names both kinds explicitly, and the default is failure:
- `GrantNormalizer` drops the grant, and `PredicateComposer` treats it as not applicable;
- the serializer and the DTO mapping throw `NotSupportedException`;
- `GrantNormalizer.Intersect` returns an empty `Values` set for a pair it does not know.

The default is unreachable now, because the type is closed. This changes no result.

**Verification** (existing `NEvo.Iam.Tests` and `NEvo.Authorization.Tests`):

| # | Test | Expected |
|---|---|---|
| E1 | A stored matrix: several scoped assignments, restrictions, direct grants, an invalid restriction, an unregistered permission, an empty set | The snapshot grants of `IAuthorizer`, `GetSubjectAccess.EffectiveGrants` and `Evaluate(ReadSubjectAsync)` are equal, provenance included |
| E2 | `AssignRole`, `GrantPermission`, `UpdateRolePermissions` and `ApplyRoleTemplateProposal` on subjects with and without existing access | The evaluated candidate grants equal the subject's grants after the commit minus those before it, compared by provenance and permission |
| E3 | Property test over generated sets A and B of assignments and direct grants, over one set of roles | `Evaluate(A ∪ B)` = `Evaluate(A) ∪ Evaluate(B)` |
| E4 | A source check over `src/NEvo.Iam` | `GrantNormalizer.Normalize` and `new AccessSource(` occur only in `IamEffectiveAccess` |
| E5 | The existing management, bootstrap and provider suites | Pass unchanged |

E4 is what guarantees that an expansion added to `Compose` reaches every path.

### 7d. Role concurrency: anti-escalation under concurrent changes (owner decision 8af3287b on 0980464d, DEC-25)

**Problem.** An effective grant from a role depends on two sets of rows: the role's
permissions and the role's assignments. `AssignRole` reads the first and writes the second.
A role edit reads the second and writes the first. Each checks anti-escalation against
committed state, and neither writes a row the other one writes. So both can commit, and the
combination is checked by nobody (write skew).

**Reproduced** on SQL Server (LocalDB) with the current code, in both orders, under
`READ COMMITTED` with and without `READ_COMMITTED_SNAPSHOT`. Actor X may give
`invoices.read` on tenant B. Actor Y may give `invoices.approve` only on tenant A. X assigns
a role to Z on tenant B while Y adds `invoices.approve` to that role. Both succeed, and Z
holds `invoices.approve` on tenant B, which neither actor may give. SQLite cannot show this:
it serializes the writers.

**Invariant.** *Every committed combination of a role's permissions and assignments was
checked as a whole by the operation that completed it, or was established by the host's
bootstrap or approved system-role upgrade (§7e).* The role is the concurrency boundary, and its revision is the only token.

**Model.** `RoleEntity` gets `long Revision`, mapped with `IsConcurrencyToken()`. The
application increments it. It is not a provider `rowversion`, and `UpdatedAt` is not used
for it: a timestamp can repeat. A new role starts at 0, and a migration adds the column with
default 0. The revision is internal: no query, command or audit record exposes it.

**Protocol**, in one internal component, `NEvo.Iam.Features.RoleRevision`, used by every
participant:

1. **Read the role first**, tracked, before its permissions, its assignments and anything
   derived from them (`ReadAsync`).
2. **Validate**: catalog, scope, restrictions and anti-escalation (§7, §7c).
3. **Advance** (`AdvanceAsync`): increment the revision and save only that, before adding any
   other change. EF Core issues `UPDATE … WHERE RoleId = @id AND Revision = @read`. No
   matching row means another participant committed in between: the result is
   `Left(IamConcurrencyConflictException)`.
4. **Write** the operation's own rows and its audit records in the same coordinator
   transaction. The revision, the change and the audit commit or roll back together.

- **Why the read order matters.** A change committed after step 1 makes step 3 fail. If the
  dependent rows were read first, a change between the two reads would go unnoticed.
- **Why the advance is a separate save.** The conflict is found before any insert, so it is
  never reported as a unique-key or foreign-key error. All participants also lock the role
  row first, which avoids lock-order deadlocks between them.
- **Isolation.** The protocol needs `READ COMMITTED` or stronger, which is the default of the
  supported providers. No isolation level, lock hint or global transaction default changes.
  A host that raises the level keeps the guarantee, but the losing operation may then get the
  provider's own error (a deadlock victim, or an update conflict under snapshot isolation)
  instead of `IamConcurrencyConflictException`, and an opted-in engine retry may repeat a
  deadlock victim. The tests cover `READ COMMITTED` only, with and without row versioning.
  `READ UNCOMMITTED` is not supported for the IAM store: a dirty read could return the new
  revision together with the old dependent rows.

**Operations reviewed.**

| Operation | In the boundary? | Reason |
|---|---|---|
| `AssignRole` | **Yes** | Checks the role's permissions, adds an assignment with its scope and restrictions. It now reads the role tracked and advances it |
| `UpdateRolePermissions`, `ApplyRoleTemplateProposal` | **Yes**, through `RolePermissionChange` | Checks the assignments, changes the permissions. It always advances, also when it only removes permissions or changes nothing |
| `IamBootstrap` | **Yes** | It assigns `iam-administrator`. Without the advance, a concurrent proposal for that role would not see the new assignee. It reads and advances the role after the nonce claim, so the lost-race rule is unchanged. A conflict rolls the claim back and fails the start; the next start runs it again |
| `IamSystemRoleUpgrade` (§7e) | **Yes** | It changes the permissions of `iam-administrator` under a host approval |
| `RevokeAssignment`, `RevokeGrant` | No | They only remove access, and access is additive (§7c, invariant 3). A concurrent role edit checks at most one assignment too many. A revocation must not fail because of a role edit |
| `GrantPermission` | No | A direct grant does not depend on a role |
| `CreateRole` | No | A new role has no assignee. The primary key settles two creations with one id |
| `DismissRoleTemplateProposal` | No | It does not change the role. The proposal's own status is a concurrency token (§7e) |
| Template synchronization | No | It creates roles once and adds proposals. It never changes an existing role's permissions |
| Catalog synchronization | No | It changes the catalog state, not grants. `AssignRole` still rejects a role with an unresolved permission |

There is no command that edits an existing assignment's scope or restrictions, or that
deletes a role.

**Rule for later operations.** An operation that changes what a role gives, or to whom, reads
and advances the revision of **every role its evaluation depends on**: an edit of an
assignment's scope or restrictions, role deletion, and with role inheritance each role in
the evaluated hierarchy. Bulk DML bypasses the token, so these tables are never written with
`ExecuteUpdate` or `ExecuteDelete`. A write by the host outside NEvo.Iam is not protected.

**Conflict result.** `IamConcurrencyConflictException` (public, in `NEvo.Iam`) derives from
`InvalidOperationException` and implements `IAuditReasonCode` with `concurrency-conflict`.
The whole operation rolls back. No success record remains, and exactly one `Failed` record
with that reason is written. Over HTTP it follows the existing mapping of other errors (500).

**Retry: a new dispatch, never inside the operation.** The engine's opt-in retry re-runs the
handler in a new DI scope, but the message keeps its authorization frame. It could therefore
reuse the actor's snapshot, up to `AccessSnapshotMaxAge` old. That is not the complete
validation the owner requires. So the conflict is deliberately not retryable: the engine
never retries an `InvalidOperationException`, whatever `RetryMode`,
`RetryOnConcurrencyConflict` or `ShouldRetry` say. The caller may send the command again in a
new scope and frame. It then passes authorization and all validation against new state. The
system-role upgrade has no actor and may repeat itself (§7e).

**Accepted consequences.**
- Two concurrent assignments of the **same** role also conflict, and one caller must repeat.
  Assignments of different roles, and sequential ones, do not.
- The boundary covers role permissions and assignments. The **actor's** own grants still come
  from the frame snapshot (DEC-09), so a just-revoked actor may act until it expires. That is
  the existing freshness rule, and this decision does not change it.

**Verification** (`NEvo.Iam.Tests`):

| # | Test | Provider | Expected |
|---|---|---|---|
| C1 | `AssignRole` held after validation while `UpdateRolePermissions` commits | SQL Server, RCSI off and on | The assignment fails with the conflict. The role has the new permission and no new assignee. Repeated, the assignment is denied |
| C2 | The reverse: the role edit held while `AssignRole` commits | SQL Server, RCSI off and on | The edit fails with the conflict. The assignee keeps only the old permissions. Repeated, the edit is denied |
| C3 | C2 with `ApplyRoleTemplateProposal`; the proposal stays `Pending` | SQL Server | As C2 |
| C4 | A proposal for `iam-administrator` that the actor may apply (one that only removes a permission) held while a bootstrap run commits, and the reverse | SQL Server | The operation that commits first wins, and the held one fails with the conflict. When bootstrap is held: its nonce claim was already flushed, a fresh scope shows the nonce unconsumed and no new assignment, and the next start completes. When the proposal is held: it stays `Pending`, and repeating the command succeeds |
| C5 | The revision changes between the read and the advance (test interceptor on the same connection), for each participant | SQLite | Conflict; no role, permission, assignment, proposal or nonce change; no success record; one `Failed` / `concurrency-conflict` record |
| C6 | C5 with retry and `RetryOnConcurrencyConflict` enabled | SQLite | Exactly one attempt. A new dispatch loads the new state and evaluates it |
| C7 | Each participant advances the revision by one per operation, also for a role edit that changes nothing. Revocation and dismissal do not | SQLite | As stated |
| C8 | Two nested assignments of one role in one transaction | SQLite | Both succeed |

**Synchronization.** A `SaveChangesInterceptor` holds the operation at its **revision-advance
save**: the save in which a tracked `RoleEntity` has a modified `Revision`. At that point the
operation has read the role and finished its validation. It is released by a signal once the
other operation has committed, never by a delay. Holding it at its *first* save would be wrong for
bootstrap: that save is the nonce claim, before the role is read, so there would be no conflict
to observe. C1–C3 first run against the code without the token and must fail there. That code
has no advance save, so there the two commands are held at their only save.

**Where the SQL Server tests run.** They are in `NEvo.Iam.Tests` with the trait
`Category=SqlServer`. They use a new database per test, on the server named by
`NEVO_TEST_SQLSERVER`, or else on LocalDB when it is installed. With neither, they are reported
as skipped with the reason, so local `dotnet test` still needs no Docker. When the variable is
set, an unreachable server is a failure. CI sets it, with a SQL Server service container in
`.github/workflows/dotnet.yml`, so the race is tested on every pull request. The owner approved
(decision d70e41da) the public exception, the test-only reference to
`Microsoft.EntityFrameworkCore.SqlServer` (the version is already in
`Directory.Packages.props`) and that CI service container. No package under `src` gets a
provider reference.

### 7e. Host startup: concurrent synchronization and the approved system-role upgrade (DEC-26, DEC-27)

Startup runs three steps in this order, each an audited operation in its own coordinator
transaction on `"nevo-iam"`: synchronization (`IamCatalogSync`: catalog, then role
templates), the system-role upgrade (`IamSystemRoleUpgrade`, new) and bootstrap
(`IamBootstrap`). Several hosts may start at the same moment.

#### Concurrent synchronization (owner decision 5122a385 on 3af4d5e2, DEC-27)

**Problem, reproduced** on SQL Server with the current code, with two and with four hosts: hosts
that read the same state insert the same rows, and all but one fail to start. The keys are
`(Source, PermissionId)`, `RoleId` and `(TemplateId, TemplateHash)`. It happens on a fresh
database and also when a new version adds a permission or changes a template.

**Rule.** After a **recognized** conflict, `IamCatalogSync` repeats the **complete**
synchronization, catalog and templates, from the start. Each attempt uses new DI scopes, new
contexts and new transactions, and reads the persisted state again. There are at most
**5 attempts** in total (an internal constant, no option) and no delay: a loser learns of the
conflict only after the winner has committed. A step that already committed finds nothing to
do when it is repeated, so it writes nothing and records nothing.

**Order of writes.** Each step reads all it needs and decides first. Then it writes, in this
order, in its one transaction:
1. **Inserts, one row per save:** each new catalog permission, role or proposal has its own
   `SaveChangesAsync`, in a fixed key order (the system role first, then by id). A new role's
   permission rows follow in a separate save.
2. **Catalog updates**, in one save that contains only them.
3. **Audit records**, in a last save.

**Recognizing a conflict**, without provider error codes. The kind of save that failed decides,
and an internal exception carries that fact out of the operation. After the attempt has rolled
back completely:

| Failed save | Recognized when |
|---|---|
| The insert of **one** catalog permission, role or proposal: `DbUpdateException` | A new read-only context finds a row with **that row's key**: `(Source, PermissionId)`, `RoleId` or `(TemplateId, TemplateHash)`. The attempt had read it as absent, so another host committed it. No other planned key is looked at |
| The catalog updates: `DbUpdateConcurrencyException` | Always. The save contains only rows with the token |
| Everything else: a new role's permission rows, the audit records, another error of the update save, the commit, a read, cancellation | Never |

- **Why one row per save.** In a save with several inserts, EF Core cannot say reliably on every
  provider which row failed. If row B fails a constraint while another host inserts row A, a
  check over all planned keys would find A and hide B's failure. The cost is one round trip per
  **new** row, so it occurs on the first start and when a version adds something.
- **What remains.** If the failed row itself has meanwhile been inserted by another host, the
  attempt is repeated whatever the cause was. That is safe: the repeat finds the row and does not
  insert it.

An unrecognized failure stops the start at once, with that error as the cause. When the attempts
are used up, the start fails with the database error of the last attempt as the cause. The
internal exception is only a carrier and is never the reported cause. The check runs only after
the rollback: before it, the failed transaction could still hold locks on that row.

**Updates need a token too.** Two hosts can also update the same catalog row (a changed,
restored or missing permission). Today both succeed, and both write a success record.
`CatalogPermission.DescriptorHash` and `Status` therefore become EF Core concurrency tokens.
Every catalog update changes one of them. No column is added.

**Audit.**
- Audit records have their own save, after the state rows (see above). Today they share one
  save, so a lost insert is recorded as
  `audit-write-failed`, which wrongly points to the audit store.
- The losing attempt rolls back with its success records. Each change has exactly one success
  record, from the host that made it.
- Each lost attempt leaves exactly one `Failed` record of its operation, written by the NEvo.Audit
  observer. The reason is `database-error` for an insert, because the conflict is not yet
  confirmed when the record is written. For an update it is `concurrency-conflict`, from an
  internal exception with `IAuditReasonCode`. An Information log names the operation, the attempt
  and the repeat.

**Why the retry belongs here and not to the transaction coordinator.** The coordinator repeats
only *transient* failures, by host policy. To it, a duplicate key is a permanent error, and
that is right in general. Only the synchronization knows that its work is idempotent, that it
is derived from the persisted state, and that the row it wanted now exists. The retry removed
by an earlier review repeated *any* failure, in competition with the coordinator. This one
starts after the coordinator has returned its final result, and only for a recognized
conflict. No lock hint, advisory lock, isolation level or global transaction semantics changes.

#### Approved system-role upgrade (owner decision 25271b4d on 550e2ab5, DEC-26)

**Problem.** When `NEvo.Iam.Identity` adds its permissions to the definition of
`iam-administrator`, an existing database only gets a proposal. Nobody can apply it: the actor
must hold every added permission, and nobody does.

**Approval.** The operator names the exact version of the new definition in host configuration:

```json
{ "Iam": { "SystemRoleUpgrade": "3f6c…64 hex characters…a1" } }
```

- **The version** is the template hash of the definition: its display name and its sorted
  permission ids. The same build gives the same value on every host and in every environment, so a
  staging start shows the value for production. A later definition has another version and needs
  a new approval.
- **How the operator learns it.** While an upgrade is pending, each start logs one Warning with
  the version, the permissions it adds and removes, and the setting name. The audit record
  `iam.role-template.proposal-created` contains the same version.
- **Public surface:** one property, `IamOptions.SystemRoleUpgrade`. There is no command,
  endpoint or extra infrastructure. Configuration access to the host is the trust anchor, as
  for bootstrap recovery.

**What it does.** It changes the role's **definition**. All current holders of
`iam-administrator` get the new management permissions, as the owner decided. No assignment is
created, changed or restored, so a revoked administrator stays revoked.

**When it applies.** The approval must equal the version that **this host's own definition**
has. Then, by the state of the database:

| State | Result |
|---|---|
| The role already has this version, or its proposal is `Applied` | Nothing to do: no change, no audit record. This also covers every restart with the setting left in place |
| The proposal is `Pending` | The upgrade is applied |
| The proposal is `Dismissed` | The upgrade is applied. The operator names the version explicitly, and synchronization never proposes a version twice, so a dismissal would otherwise block it for good. The audit record names the previous status. The earlier dismissal record stays in the append-only log |
| No setting, or a value other than this host's version, while an upgrade is pending | Nothing is changed. The Warning above also states that the configured value does not match |
| A value that matches nothing, and no pending upgrade | Nothing is changed; an Information log |

A value that does not match never fails the start. Nothing is granted in that case, and in a
rolling deployment or a rollback the older hosts read the same configuration.

**Only management permissions.** The new permission set comes from the host's verified
`IamDefinitions` (`AdministratorTemplate()`), never from the JSON stored in the proposal. That
set contains only permissions defined by the IAM assemblies, and startup already refuses an
application permission registered under such an id. The step works only on
`iam-administrator`. Application templates still need an administrator.

**Transaction.** Operation `iam.system-role.upgrade`, actor `system:iam-system-role-upgrade`, one
transaction, with the §7d protocol:
1. read the role first, tracked, and check that it is the system role of this template;
2. read the proposal and the role's permissions, and decide by the table above;
3. advance `RoleEntity.Revision`;
4. replace the permission rows, set the role's display name and `TemplateHash`, set the proposal
   to `Applied`, and record `iam.system-role.upgraded` with the proposal, the version, the
   previous version, the previous proposal status, the approval (the setting name and the approved
   version), and the added and removed ids. The state is saved first and the record after it.

All of it commits or rolls back together.

**Not a permanent authorization.** The approval is spent once its version is applied: the
`Applied` status and the role's version are durable, so no restart applies it again or restores a
revoked assignment. It never matches a later definition.

**Concurrency.** A concurrent assignment, administrator-applied proposal, bootstrap or upgrade
of the same role conflicts on the revision. The step then rolls back and repeats completely, in a
new scope, for at most 5 attempts. On the repeat, a host that lost to another host finds the
version applied and continues. Repeating is safe here, unlike for commands (§7d), because the
step has no actor whose access snapshot could be old. Only two failures count as a conflict:
`IamConcurrencyConflictException` from the advance, and `DbUpdateConcurrencyException` from the save
of the state rows, which includes the proposal status. A failure of the audit save never does. Each lost attempt leaves one `Failed` /
`concurrency-conflict` record. Any other failure stops the start.

`RoleTemplateProposal.Status` also becomes a concurrency token, with no new column. Otherwise a
concurrent dismissal could mark a proposal `Dismissed` although it was applied. For
`ApplyRoleTemplateProposal` and `DismissRoleTemplateProposal`, such a conflict is
`Left(IamConcurrencyConflictException)`.

**Unchanged.** `ApplyRoleTemplateProposal` keeps strict anti-escalation, also for
`iam-administrator` and its holders (DEC-17). Bootstrap grants still reject IAM management
permissions. Without the setting, a new version, a new permission or a restart grants nothing
(R-S7).

#### Verification (`NEvo.Iam.Tests`)

| # | Test | Provider | Expected |
|---|---|---|---|
| S1 | Two hosts, and four, start together on a fresh database | SQL Server, RCSI off and on | All start. One row and one success record per change, one bootstrap run. One `Failed` record per lost attempt |
| S2 | As S1 on an existing database: the same new permission, the same changed template and the same changed descriptor | SQL Server, RCSI off and on | As S1, with one proposal |
| S3 | Failures that are no conflict: (a) the insert of B fails a constraint, and another host commits the planned key A after the rollback and before the check; (b) the audit save fails, and another host commits a planned key in the same window; (c) a failed insert whose own row does not exist afterwards; (d) a failed save of a new role's permission rows. Control: (e) as (a), but the other host commits B itself | SQL Server for (a), (b) and (e); SQLite for the rest | (a)–(d): exactly one attempt, no repeat, the start fails with that error, and one `Failed` record (`audit-write-failed` for (b)). (e): one repeat, and the host starts |
| S4 | A conflict injected into every attempt | SQLite | Five attempts; the start fails with the last database error; nothing partial remains |
| U1 | A pending upgrade with no setting, with another value, and with a restart | SQLite | The role is unchanged; the Warning names the version; the host starts |
| U2 | The matching approval, then a restart | SQLite | Every holder has the new permissions. A revoked holder does not, and assignments are unchanged. The proposal is `Applied`, with one success record. The restart changes and records nothing |
| U3 | After U2, a further definition with the old approval still set | SQLite | The role is unchanged, with a new pending upgrade |
| U4 | A fault between the revision advance and the commit | SQLite | Role, proposal, revision and success records unchanged; the next start applies it |
| U5 | Two hosts, and four, start together with the approval | SQL Server | All start; applied once, with one success record |
| U6 | The step held at its advance while `AssignRole` of `iam-administrator` commits, and the reverse | SQL Server | The step repeats and applies. In the reverse case the assignment conflicts |
| U7 | A dismissed proposal, then a restart; a dismissal racing the upgrade; a business permission added to the stored proposal JSON | SQLite | Applied once, and the record names the former status `Dismissed` and the approval; the dismissal record is unchanged. The final status matches the role; the business permission is not granted |
| U8 | An administrator applies the same adding proposal by command | SQLite | Still denied |

In S1, S2 and U5 a barrier per kind of save holds every host until all have read the old state.
It is a `SaveChangesInterceptor`, never a delay. In S3 a transaction interceptor commits the
other host's row when the rollback has completed. S1 and S2 first run against the code without
the retry and must fail there.

### 7f. Identity hardening: sign-in counter, sessions, client trust and MFA recovery (DEC-29 to DEC-33)

These rules close gaps found while `NEvo.Iam.Identity` was built. They use ASP.NET Core
Identity and OpenIddict, change no table, and need no new package.

#### MFA enrollment of a privileged account (DEC-29, implemented)

A privileged account without MFA gets no session, so it needs a way to enroll:
- After a correct password the result is `Right(MfaEnrollmentRequired)`. After the commit the
  service issues only an **enrollment cookie**, scheme `Nevo.Iam.MfaEnrollment`: 5 minutes,
  `HttpOnly`, `Secure`, `SameSite=Strict`. No endpoint, token or other account operation
  accepts it as an identity.
- The password alone never enrolls an authenticator. `BeginMfaEnrollmentAsync` also needs an
  **authorization code**: an issued one (below), or `BootstrapMfaEnrollmentCode`. The bootstrap
  code works only for the account of `Iam:Bootstrap:AdministratorSubject`, and only until its
  first completed enrollment (the marker `MfaEnrolledOnce`, which an MFA reset keeps).
- Enrollment completes only after a code of the new authenticator verifies. The enrollment
  cookie then ends, and the user signs in again with the second factor.
- The pending enrollment is in Identity's user token store. It ends on completion, on expiry
  and when the security stamp changes.
- The authorize endpoint and every code and refresh exchange apply the same rule: an account
  that needs MFA gets a token only from a session with `amr=mfa`.

#### Failure counter (DEC-30)

The failure counter is reset only when the **whole** sign-in succeeds:
- `PasswordSignInAsync` resets it only when it returns `Succeeded`, so not for
  `RequiresTwoFactor` or `MfaEnrollmentRequired`;
- `TwoFactorSignInAsync` resets it after a valid code, as before.

Otherwise somebody who knows the password could enter it again after every few wrong codes and
never reach the lockout. A completed enrollment and `ResetAccountPassword` still clear the counter:
the first needs more than the password, and the second makes the password useless. The self-service
calls are in §7g.

#### Management access needs MFA at once (DEC-31)

A session, or an access token, obtained with the password alone must never give IAM management
access, also when its account receives a management permission later. Two mechanisms:

**1. Enforcement: immediate, in `NEvo.Iam`.** `IamAccessProvider` is the only way stored access
reaches a decision: `[RequirePermission]` on commands **and queries**, `IAuthorizer`,
`AntiEscalationGuard` and `PrincipalGuard` all use the snapshot it supplies. It therefore withholds
every IAM management permission (`IamDefinitions.IsManagementPermission`) from an identity that did
not prove MFA. Business permissions are not affected.

| Execution identity | Management permissions |
|---|---|
| A user, no other subject | Only when the validated claims (`ActorClaims`) prove MFA: at least one authenticated `ClaimsIdentity`, and **every** authenticated one carries `amr` = `mfa` |
| A user without claims (a job or a test that names only the id) | Withheld: nothing proves MFA |
| Delegated, with a user as the subject | Withheld: the claims describe the actor, not the subject |
| Delegated from a user to a service or system subject | Only when the actor proved MFA |
| A service (client credentials) or `system`, with no user involved | Not affected |
| Bootstrap and startup synchronization | Not affected: they write directly and use no snapshot. The bootstrapped administrator needs MFA to use the access |
| Any identity in Development | Not affected (the approved exception) |

- **No time window.** The rule looks at the identity of the request, not at when the permission was
  granted. It adds no database read and does not depend on `ValidationInterval`, on
  `AccessSnapshotMaxAge` or on host policies.
- **It belongs to `NEvo.Iam` and is always on,** also in a host without `NEvo.Iam.Identity`: a
  bearer API with embedded IAM has only the token to go by. An external identity provider must
  therefore send `amr` with `mfa`, or its claims must be mapped to it where the host validates the
  token. Without it, users get no management access there. There is no option to turn this off.
- **The claim** is read as `amr`, and under the name the .NET JWT handler maps it to by default,
  `http://schemas.microsoft.com/claims/authnmethodsreferences`. `acr` is not read. A principal can be
  merged from several authentication schemes, so `ClaimsPrincipal.HasClaim` is not enough: it would
  accept the MFA of one user for another. An unauthenticated identity in it does not matter.
- **Development** is `IHostEnvironment.IsDevelopment()`. Without a registered environment the host
  counts as production, as in `NEvo.Iam.Identity`.
- **One rule object.** The internal `IamMfaRule` in `NEvo.Iam` holds the claim check and the
  Development exception. The provider uses it, and `IamMfaRequirement` of `NEvo.Iam.Identity`
  takes both from it instead of its own copy.
- **Full access stays visible (§7c).** The filter is a separate last step of the provider,
  `IamEffectiveAccess.WithoutManagement(source, definitions)`. `GetSubjectAccess`, the question "is
  this account privileged" and the evaluation of changes use `ReadSubjectAsync` without it. So an
  account does not stop counting as privileged because its session has no MFA.
- **No way around the provider.** Startup fails with `AuthorizationConfigurationException` when an
  IAM management permission is registered but the active `IAccessProvider` is not the one
  `UseNevoIam` registered. Otherwise local roles or a custom provider could grant the permission
  without the rule.
- **Result:** the ordinary `PermissionDeniedException` (403) with its denial audit. An Information
  log says that management access was withheld because the identity has no MFA.

**Tokens.** The access token now carries `amr`, copied from the session at the authorize endpoint
and kept through code and refresh exchange. A token issued before the grant to a password-only
session has no `amr`, so it never gains management access, however long it is valid. As before, the
authorize endpoint and every code and refresh exchange refuse a token at once when the account needs
MFA and the session or grant has none.

**2. Session end: periodic, in `NEvo.Iam.Identity`.** Identity's security-stamp validation also
applies the MFA rule: when the account now needs MFA (§7c) and the session has no `amr=mfa`, the
session is rejected and its cookie removed. The next sign-in returns `MfaEnrollmentRequired` or
`RequiresTwoFactor`.
- It is one derived `SecurityStampValidator<IamUser>`, at Identity's existing, configurable
  `ValidationInterval` (30 minutes by default). There is no read per request.
- Until then the session still works for everything except management access.
- When the access cannot be read, the request fails. The session is not accepted.

#### Trusted redirect destinations (DEC-32)

Clients are registered with automatic consent: the user is never asked. Without a further rule a
holder of `iam.clients.manage` could register a client that sends users' codes to an address of
their choice, and act with those users' business permissions. The **host** therefore decides
where codes may go.

**Configuration.** `IamIdentityOptions.TrustedRedirectUris` (`Iam:Identity:TrustedRedirectUris`)
is a list of complete URIs, for redirect and post-logout redirect URIs. It is read from host
configuration only. It is not stored in IAM, no command or endpoint changes it, and
`iam.clients.manage` gives no way around it. A change needs a restart.

**Matching.** Ordinal comparison of the text as written, port and path included: the list entry
against the URI of the command or, for a registered client, the string OpenIddict stored. OpenIddict
keeps the original text, so nothing is normalized: `https://App.example.com/cb` and
`https://app.example.com:443/cb` are both different from `https://app.example.com/cb`. There are no
wildcards, no prefixes and no approval of a whole origin.

| Environment | List | Result |
|---|---|---|
| Outside Development | empty | No redirect URI is trusted. The host starts, because client credentials need none, and logs a Warning |
| Outside Development | not empty | Only listed URIs |
| Development | empty | Every well-formed URI, as today, with a Warning |
| Development | not empty | Only listed URIs |

**Form of an entry.** Absolute, without fragment, user information or `*`. Outside Development it
must be `https`, with two exceptions for native applications (RFC 8252), which only a **public**
client may use:
- `http` on the loopback literals `127.0.0.1` and `[::1]`, with a fixed port (`localhost` is not
  accepted);
- a private-use scheme in reverse-domain form, for example `com.example.app:/callback`.

An invalid entry fails startup and is named in the message.

**Where it is enforced.** One internal component, `RedirectTrust`, answers "is this URI trusted
for this client type". It is used:
1. by `RegisterClient` (redirect and post-logout URIs) and `ChangeClientRedirectUris`, before the
   write. A refusal is the existing validation failure; its audit reason is
   `redirect-not-trusted`. The check is in `IamClientWrites`, so no path that writes a client
   misses it;
2. at the authorize endpoint, and on every authorization-code and refresh exchange: **all**
   redirect URIs registered for the client must be trusted. This covers clients that were
   registered before the policy, or whose destination the host has since removed;
3. at the end-session endpoint, for the requested post-logout URI.

In 2 and 3 a refusal never redirects to the refused URI: the error is shown by the server itself. At
the authorize and end-session endpoints the check is therefore an OpenIddict **validation event
handler**, right after OpenIddict's own check of the registered URI, and not code in the endpoint.
There a refusal is answered locally with 400, while a `Forbid` from the endpoint is sent to the
client's URI. This was checked for the authorize endpoint against OpenIddict 7.10.1, also with
`prompt=none`. Everything the endpoint itself refuses comes later, so it goes to a trusted URI only.
A refusal writes a Warning with the client id and no audit record, because anonymous requests can cause
it. Client credentials are not affected.

**Unchanged guarantees.** OpenIddict still requires the requested URI to equal one registered for
the client. PKCE stays mandatory for every client with the authorization-code flow. The
anti-escalation check over the client's own `service:<clientId>` grants stays.

**Changing the list.** To move a client: add the new URI to the list, change the client, then
remove the old URI from the list. No command changes the **post-logout** URIs of a client: for those,
delete the client and register it again. Removing a URI does not end existing access tokens; they expire.

**First-party only.** A client with automatic consent is a **trusted first-party application**:
the host vouches for it by listing its redirect URIs. Third-party applications, a consent page and
application permissions delegated by the user are future extensions, not built here. So are
variable loopback ports.

#### MFA recovery: a code returned once to the administrator (DEC-33)

When a privileged user loses the authenticator, an administrator resets MFA and issues an
enrollment code. `IssueMfaEnrollmentCode` (`iam.accounts.manage`,
`POST /accounts/mfa-enrollment-code`) is the built-in way. No sender is required.

**Recovery flow.** The order matters, because every step before the last changes the security stamp
and so ends earlier reset tokens and codes:
1. The administrator verifies the person and runs `ResetAccountMfa`.
2. When the password is lost or may be known to others, the administrator runs
   `ResetAccountPassword`, and **the user sets the new password** with the link from the e-mail.
3. Only then does the administrator run `IssueMfaEnrollmentCode` and hand over the code through a
   separate channel.
4. The user signs in with the password, gets `MfaEnrollmentRequired`, enters the code, enrolls, and
   signs in again with the second factor.

Running step 1 after `ResetAccountPassword` would make the link in the e-mail invalid. The package
doc says so, and the remedy: run `ResetAccountPassword` again.

`ResetAccountMfa` does not clear the failure counter and does not end a lockout. It removes a factor,
so it must not give new attempts as well. `ResetAccountPassword` does both, because the old password
stops working. A locked account cannot enroll until the lockout ends.

**The code:**
- 32 random bytes from the system's cryptographic generator, Base64Url. As for client secrets,
  the endpoint generates it, passes it to the command and returns it in that one response, with
  `Cache-Control: no-store`, only after the commit. The command's `ToString` leaves it out, and
  the handler refuses a code of another form.
- Only its SHA-256 hash is stored, with the expiry, the security stamp and the issuer, in
  Identity's user token store (`[NevoIam]`/`MfaEnrollmentCode`). There is one entry per account,
  so a new code replaces the previous one. A password hash is not needed for 256 random bits.
- It works for that account only, for `MfaEnrollmentCodeLifetime` (1 hour), and until the
  security stamp changes.
- `IIamMfaEnrollmentAuthorization.CreateCodeAsync` stays, for host code, and uses the same store.
  The data-protection token provider that issues today's codes is removed.

**Issuing is refused** for an unknown or deactivated account, for an account with MFA still
enabled (reset it first), for an account **without a password** (the user must set it first, and
setting it would end the code), and for the **actor's own account**: resetting and re-enrolling
oneself would bypass the rule that removing MFA needs a code.

**Anti-escalation.** Password reset, MFA reset and code issuance together can take over an
account, so all three make the same check: the account holds no grant beyond the actor's own
(`PrincipalGuard`). The check is **repeated when the code is used**. The current actor is then the
enrolling user, so `PrincipalGuard` cannot make it. Instead the stored access of the issuer and of the
account are read and evaluated (`IamEffectiveAccess`), and compared with the same static rule,
`AntiEscalationGuard.Covers`. The code is refused unless the issuer:
- is still usable: an active account, or a client that is still registered;
- still holds `iam.accounts.manage`;
- covers every grant of the account. A permission this host does not register fails closed.

So a code of a deactivated or demoted administrator does not work, nor one for an account that has
since gained access the issuer lacks. Codes of `CreateCodeAsync` have no issuer
and skip only this repeated check: they come from trusted host code.

**Use:**
- A code is accepted only together with the enrollment cookie, so after the correct password.
- Consuming it, starting the enrollment and their audit record commit in one transaction. Two
  simultaneous uses both change the account row, and Identity's concurrency stamp lets only one
  commit.
- A wrong, expired, used or replaced code gives the same `EnrollmentNotAuthorized` error, is
  compared in constant time and counts towards the lockout. `AccountRequestLimit` applies too.
  With DEC-30, entering the password again does not reset the counter.

**Audit.** Issuance is `mfa.enrollment-authorized` (actor, account, expiry). Consumption is part of
`mfa.enrollment-started`, with the kind of authorization (`issued` or `bootstrap`) and the
issuer. A refusal is `mfa.enrollment-failed` with a reason. No record or log contains a code or its
hash.

Other ways to deliver a code can be added later as an extension point.

#### Verification (`NEvo.Iam.Identity.Tests`, where not stated otherwise)

| # | Test | Expected |
|---|---|---|
| H1 | Wrong second-factor codes with the correct password entered between them, up to the threshold | Locked out. Until then the counter only rises, also across correct passwords. Identity sets it to 0 when the lockout starts, and a complete sign-in resets it |
| H2 | H1 with wrong enrollment codes and `MfaEnrollmentRequired` | Locked out |
| H3 | A password-only session, then the account gets an IAM management permission; the security-stamp validation runs after the interval (fake time) | Before it, the session stays valid for everything but management (H15). At it, the session is rejected and the cookie removed. A session with `amr=mfa`, and one of an unprivileged account, stay valid. In Development nothing changes |
| H4 | Outside Development with an empty list: register a client with a redirect URI, change one, authorize with a client written directly to the store, also with `prompt=none`, a wrong scope and without PKCE | All refused, nothing stored. Every authorize response is a local 400 without a `Location` header. A client-credentials client still works |
| H5 | Registration, change and post-logout with an unlisted URI, including a different port, an explicit default port, path, letter case of the host, trailing slash or query, and another path on a trusted origin | Commands: refused with `redirect-not-trusted`. End-session: a local error, no redirect |
| H6 | An existing client whose URI is removed from the list | Authorize, code exchange and refresh are refused, without a redirect |
| H7 | List entries: `http` on a normal host, `localhost`, fragment, user information, `*`, relative URI, outside Development | Startup fails and names the entry. Loopback literals and a private-use scheme start, and only a public client may use them |
| H8 | An actor with every IAM permission | No command or endpoint changes the policy, and no client reaches an unlisted URI |
| H9 | A listed URI: the complete flow, without PKCE, and with another listed URI not registered for that client | The first works; the other two are refused |
| H10 | The full recovery flow: `ResetAccountMfa`, `ResetAccountPassword`, the user sets the password with the e-mailed token, issue, sign in, enroll, sign in with the second factor; and the same without the password steps | Works. The code is in that one response only. No audit record, log entry or table contains it |
| H11 | A code used twice, twice at once (SQL Server, trait `Category=SqlServer`), after expiry, after a newer code, after a password or MFA reset, after the user completed a password reset, for another account, without the password | Refused every time. Of two uses at once, exactly one succeeds |
| H12 | Issue for an account with more access than the actor, for the actor's own account, for one with MFA enabled, without a password, or deactivated | Refused, one failure record, no code stored |
| H13 | After issuing: the account gains access that the issuer lacks; the issuer loses access; the issuer is deactivated | The code is refused |
| H14 | An audit fault while issuing and while consuming | Nothing changes: no code is returned, and the unused code still works |
| H15 | A password-only cookie session; then the account gets `iam-administrator`; then a management command and a management query, before and after the periodic validation | Both denied from the first request after the grant (403, denial audit). After the validation there is no session. After sign-in with MFA both work |
| H16 | An access token issued to a password-only session before the grant, used at a bearer API with embedded `NEvo.Iam` and without `NEvo.Iam.Identity`; then authorize, code exchange and refresh | Command and query denied. All three token requests refused at once. A token from an MFA session carries `amr` and works, also after a refresh and with the default claim mapping of the JWT handler |
| H17 | Each row of the identity table above, for a command and a query (`NEvo.Iam.Tests`) | As stated. Merged principals: one identity with MFA and one without, in either order, is withheld; both with MFA is granted; one with MFA plus an unauthenticated one is granted. Business permissions of the same identity stay. `GetSubjectAccess` of the account still shows its management permissions, and the account still counts as privileged |
| H18 | A management permission registered with local roles or a custom provider; no `IHostEnvironment` (`NEvo.Iam.Tests`) | Startup fails; the host counts as production |

### 7g. Follow-ups from the Task reviews (DEC-30, DEC-31, DEC-35)

The implementation of this delivery is finished. Its reviews left the points below. **One new Task,
`iam-review-followups`, delivers all of them.** It needs no new package, public type, option or
migration.

#### An EF inbox takes no part in a transaction on another database (DEC-35)

A host with an inbox in its business database and embedded IAM in another database gets a failure
(500) for every IAM command: the handler runs in a transaction on `nevo-iam`, and the inbox context
cannot join it. The example works around it with its own `IMessageInbox`.

`EntityFrameworkMessageInbox` therefore takes no part when the active transaction is on a **different
connection** and the inbox context is registered for **another store**. `IsAlreadyProcessedAsync`
then answers `false`, `RegisterProcessedAsync` writes nothing, and the transaction is not marked
rollback-only. The connection is checked first, because it alone decides whether both can commit
together:

| # | Active EF transaction and inbox context | Result |
|---|---|---|
| 1 | No active EF transaction | As today |
| 2 | The context uses the connection of the transaction, whatever its registration | Joins and deduplicates, as today |
| 3 | Another connection, and the context is registered for another store than the transaction | Takes no part (new) |
| 4 | Another connection, and the context is registered for the store of the transaction, or for no store | `TransactionGuaranteeException` and rollback, as today. This is a configuration mistake and must not silently switch deduplication off (`MismatchedInboxContext_IsRejected_AndRollsBack` stays) |

- "The connection" is the same `DbConnection` object, as in today's enlistment check. Two stores that
  share one connection stay in row 2, so their messages are still deduplicated.
- The store of a context is the one it was registered for with the EF transaction builder
  (`EfStoreRegistry.FindStoreKey`). The rule knows nothing about IAM.
- **No signature changes.** The inbox still gets only its context and `IEfTransactionCoordinator`. The
  answer to "is this row 3" comes from an **internal** member of NEvo's coordinator implementation,
  which holds the registry; `NEvo.EntityFramework` already shows its internals to
  `NEvo.Messaging.EntityFramework`. With any other implementation of the interface the behaviour stays
  as today.
- **Consequence, documented:** a message in row 3 is **not deduplicated**. A second delivery runs its
  handler again. Deduplication needs the inbox row and the changes in one transaction, and two
  connections cannot give that. Before, every message in row 3 failed, so no host loses a protection it
  had.
- The **outbox** does not change. A context that cannot join is still rejected, because leaving out an
  outgoing message would lose it.
- The example loses `Iam/BusinessInbox.cs` and `AddBusinessInbox`, and uses
  `AddEntityFrameworkInbox<ExampleDbContext>()` alone.

#### Password change and the failure counter (DEC-30)

`ChangePasswordAsync` no longer resets the failure counter of an account with MFA enabled. Otherwise
somebody with a live session and the password could change the password between wrong codes of
`RemoveMfaAsync` and never reach the lockout. For an account without MFA the correct password is the
whole proof, so the reset stays. A valid code in `RemoveMfaAsync` still resets the counter.

#### Smaller corrections

- **Permissions of `NEvo.Iam.Identity` without `AddNevoIamIdentity`.** A host can register them with
  `AddPermissionsFrom(...)` alone. `IamDefinitions` does not know them then, so the MFA filter misses
  them. Startup fails with `AuthorizationConfigurationException` when a registered permission type is
  defined in an IAM assembly (`IamDefinitions.ManagementAssemblies`) but is not a known management
  permission. The message names the permission and `AddNevoIamIdentity`. The defining type decides,
  never an id prefix. `PermissionRegistry` drops the types today, so it keeps the defining type of each
  permission, readable through an internal member; `NEvo.Authorization` already shows its internals to
  `NEvo.Iam`. `IPermissionRegistry` does not change.
- **Enrollment code from a `system` identity.** `IssueMfaEnrollmentCode` is refused with a validation
  error when the effective issuer is neither a user nor a service: no use of such a code is ever
  accepted. The message points to `IIamMfaEnrollmentAuthorization.CreateCodeAsync`.
- **T26 depends on the test order.** `ExampleHostTests` fails when many other hosts ran in the same
  process before it (EF Core's warning about more than twenty service providers). It moves to
  `NEvo.ExampleApp.Tests`, which already references the example's identity host and runs in its own
  process. It keeps the trait `Category=SqlServer`. The warning is not suppressed in the example host.
  Its helpers are not available there: the browser steps use the `IdentityBrowser` of that project, and
  the shared SQL Server helper file is linked, not copied. The
  comment in `.github/workflows/dotnet.yml`, `local-setup.md` and `testing-strategy.md` name
  `NEvo.ExampleApp.Tests` among the projects with SQL Server tests.
- **Tests that prove too little:** H4 gives its client the `offline_access` scope permission, so that
  only the redirect policy can refuse the request. The per-role filter of DEC-34 gets a test in which
  the restriction is not a subset of the scope. `ResetAccountMfa` gets a test that it keeps the
  counter and the lockout. `PackageBoundaryTests` allows the hosting abstractions for
  `NEvo.Authorization` only.
- **Text:** the XML comment of `AssignFromClaim(string, Action<AssignmentBuilder>)` states the rule of
  DEC-34. The walkthrough calls `GET /iam/audit?take=100`. `coding-conventions.md` names
  `IEventStreamStore`.

#### Verification

| # | Test | Expected |
|---|---|---|
| H19 | An account with MFA: wrong codes for `RemoveMfaAsync` with successful password changes between them; the same for an account without MFA with wrong current passwords | With MFA: locked out at the threshold. Without MFA: a password change resets the counter |
| H20 | An embedded host that registers the permissions of `NEvo.Iam.Identity` without `AddNevoIamIdentity`; the same host with it | Startup fails and names the permission; the second host starts |
| H21 | `IssueMfaEnrollmentCode` by a `system` identity that holds `iam.accounts.manage` | Refused, no code stored, the account's counter unchanged |
| H22 | `ResetAccountMfa` on an account with failures, and on a locked one | `AccessFailedCount` and `LockoutEnd` unchanged |
| I1 | Row 3: two connections, an inbox context registered for one store and a handler transaction on the other (`NEvo.Messaging.EntityFramework.Tests`) | The handler's change commits, no inbox row is written, a second delivery runs again |
| I2 | Rows 1, 2 and 4, and the outbox on another connection. Row 2 includes a context registered for **another** store on the **same** connection | As stated. In that case the second delivery is recognised, and the inbox row rolls back together with the handler. The existing mismatch tests pass unchanged |
| I3 | ServiceA with the handler-level inbox and embedded IAM (`NEvo.ExampleApp.Tests`): an IAM command, then a business command delivered twice | The IAM command succeeds. The business command runs once |
| T26 | `NEvo.ExampleApp.Tests` run as a whole, with `ExampleHostTests` last | Passes |

### 8. Designed only (levels 4–6, R-X1–R-X4)

- **Remote access provider (level 4).** It must apply the MFA rule of §7f in the calling process,
  which knows the identity. `RemoteIamAccessProvider : IAccessProvider` calls
  IAM over HTTP as an authenticated service. The effective-access **wire contract v1
  draft** (language-neutral, with no CLR names) is:

  ```json
  { "schemaVersion": 1, "subject": {"kind": "user", "id": "user-123"},
    "application": "erp", "revision": "42", "resolvedAt": "2026-12-21T10:00:00Z",
    "grants": [ { "permission": "invoices.read",
                  "constraints": { "company": {"values": ["A","B"]} } },
                { "permission": "invoices.export",
                  "constraints": { "company": {"unrestricted": true} } } ] }
  ```

  - The cache key is `issuer + subject + context fingerprint + application + revision`. The
    fingerprint covers the trusted execution context and is constant without extensions (§8a).
  - An expired or missing cache entry triggers resolution. A resolution failure returns
    `Left`, never allow.
  - The freshness bound is configurable.
- **D3 delegation.** A signed delegation token issued by IAM (or OAuth token exchange)
  carries `Subject` in an `nevo-auth-delegation` header, with an audience and TTL. It
  would populate `ExecutionIdentity.Subject` only after verification, and needs an
  outbound header policy, which is added then.
- **Trusted execution context (level 5).** See §8a. Tenancy is one extension of it.
  Neither `ExecutionIdentity` nor any other core type gains a `Tenant` property.
- **Standalone IAM.** A thin host composes the same `NEvo.Iam*` modules. Manifest
  provisioning (registry export → authenticated catalog import) replaces in-process sync.
  Federation links `(issuer, subject)` external identities, never by email.

### 8a. Trusted execution context (level 5, design only; DEC-24)

This answers open question N5: a generic, typed context instead of a dedicated tenant.
**Nothing in this section is built in this delivery.** Type names are working names, and
the public contract is decided in the Specification that delivers the first extension.

**Five separate concepts:**

| Concept | Question it answers | Example | Where it lives |
|---|---|---|---|
| Execution identity | Who executes, and for whom? | `user:anna` | `ExecutionIdentity` (actor and optional subject). It never carries a tenant, an organization or a position |
| Trusted execution context | In which validated setting does it run? | tenant `T1`; acting for organization unit `sales` | The authorization frame, next to the identity |
| Assignment source | Why does a principal have access? | an IAM role, a membership, a position in an HR system | Behind the access provider |
| Permission scope | Which data does a grant cover? | `company` in {A, B} | Grant constraints (dimensions) |
| Isolation boundary | What can no grant ever cross? | rows of tenant `T1` only | A separate filter and write check that reads the trusted context |

One business term can appear in several rows. A department can be a scope dimension, an
assignment source and a context value, and each use is modelled separately.

**Shape.** The trusted context is an immutable set of typed entries, held by the frame:
- An extension declares a **typed key** with a stable, language-neutral id and an
  invariant wire form. This is the `ScopeDimension<T>` pattern, so reading a value is type
  safe and involves no CLR names.
- Each key belongs to one extension. A duplicate key id fails startup.
- The core knows only keys, wire values and a canonical fingerprint. It gives no key a
  meaning. A first-party tenancy package, an organization extension and an application's
  own key all use the same mechanism and can be active together.
- With no extension installed the context is empty. There is nothing to configure, no
  extra call and no tenant placeholder (R-S6).

**Establishment (R-S3).**
1. A request may carry a *selection*, such as a route value, a host name, a header or a
   token claim. A selection is always untrusted input.
2. The extension validates it for the **effective principal** against its authority, for
   example "is `user:anna` a member of `T1`?", and only then produces the entry. A failure
   returns `Left` before the handler runs. It never falls back to another value or to
   "none".
3. Validation can need I/O, while a frame's identity is read synchronously. So the
   extension establishes the context at an asynchronous entry point and opens a frame that
   has it:
   - over HTTP, in a middleware after authentication;
   - in a job or consumer, through an explicit trusted scope, like
     `IExecutionIdentityScope.Begin`;
   - a message reuses the frame it is dispatched in (stage 300). Headers never select a
     context.
4. An extension can declare its key **required**. An operation without the entry then fails
   closed. This also covers a forgotten middleware.
5. An entry that depends on another one (an organization unit within a tenant) declares
   that dependency and is validated after it.

The DEC-09 rule stays: establishing the identity and context never calls the access
provider.

**Snapshot isolation.** The context is pinned in the frame. The §1 isolation rules apply to
it exactly as to the identity:
- A different entry means a different frame with its own memo. A snapshot resolved in `T1`
  is never used in `T2`, and leaving the inner frame restores the outer one.
- **A frame opened for another identity inherits no context**, because the entries were
  validated for the previous principal. The code that opens it states the context again.
- `AccessRequest` and `AccessSnapshot` carry the context. The provider resolves access for
  the identity in that context.
- **Grants that depend on a key.** A key declares whether access depends on it. If it does,
  the active provider must declare that it resolves by that key, or startup fails. This is
  the DEC-06 capability pattern. A provider therefore never ignores a tenant silently.

**Cache identity (level 4 onwards).** The cache key is `issuer + subject + context
fingerprint + application + revision`:
- The fingerprint covers **every** entry, in key-id order, with an unambiguous encoding. No
  entry can opt out. A value that need not separate access, such as a correlation id, does
  not belong in the trusted context.
- An empty context has one fixed fingerprint, so simple applications gain no variants.
- The remote contract carries the entries as a language-neutral map, for example
  `"context": {"tenant": "T1"}`. IAM returns the subject, application and context it
  resolved for, and the caller rejects a response that does not match its request. IAM
  rejects a key it does not know.

**Isolation boundaries (R-S6).** An extension can turn an entry into a boundary: an EF
named query filter for reads (C2) and a check of the written rows. A boundary is enforced
independently of grants, so an `Unrestricted` grant stays inside it. Crossing it needs an
explicit administrative context with its own permission and audit. Not every entry is a
boundary: an "acting organization unit" can only select access. Raw SQL stays outside, as
in §5.

**Across processes and asynchronous messages.**
- **Today (D1).** Neither identity nor context crosses a process. In-process children
  inherit the frame. A message handled from the outbox or a broker has no context, because
  reserved headers are stripped on persist and at ingress.
- **Without delegation.** The consumer runs under its own identity. A tenant id in the
  message body is ordinary data, so it is a *selection*. The consumer's extension validates
  it for the consumer's own principal and opens a frame. This needs no new trust mechanism.
- **With signed delegation (D3).** The token carries the entries next to the subject, bound
  to the audience and lifetime. The receiver verifies the token, accepts only keys it
  knows, and validates each entry again under its own rules, because membership may have
  ended while the message waited. An expired token is rejected. An entry never travels as a
  plain header.

**Audit.** The context entries of the frame are captured when the audited operation starts,
as the actor is, so failure records have them too. They become additional audit metadata.
`ApplicationContext` stays what it is now, a fixed label of the host.

**Fit with the current code.** Everything above is additive, so no level 5 code or
placeholder is needed now:

| Current element | Later change |
|---|---|
| `ExecutionIdentity`, `Principal` | none |
| Frame, `AuthorizationFeature` | both are created internally and gain the context. Frames are already compared by memo, not by identity |
| `IExecutionIdentityScope.Begin(identity)` | gains an overload with a context. The current one means "empty context" |
| `AccessRequest`, `AccessSnapshot`, `ConditionContext` | gain an optional property |
| `IAuthorizationExecutionState` | gains the context. Implementations are framework packages |
| Predicate cache | none: it is stored on the snapshot, which belongs to one context |
| `AuditMetadata`, `AuditMetadataBuilder` | gain the context entries |

### 9. Extension direction of NEvo.Iam (requirements for later Specifications)

NEvo.Iam is an extensible IAM framework with a built-in RBAC implementation, not a closed
implementation of one access model (DEC-23). The same foundation must serve simple
applications, multi-tenant SaaS, single-company organization structures, project-based and
hierarchical access, and application-specific models. Extensions must combine with each
other. **None of them is built here, and no public abstraction is added for them.** This
section records what a later design must meet (overview R-X4) and which current choices it
starts from.

| Requirement | Starting point now | Constraint on the later design |
|---|---|---|
| **Generic dimensions** | `ScopeDimension<T>` is application-defined. The core names no tenant, company, department or project | Keep it that way. First-party dimensions belong in extension packages |
| **Assignment sources** (membership, position, external systems) | Assignments and direct grants name a principal `(kind, id)` | Model the assignee (group, unit, position) separately, and resolve it to principals. Do not extend `PrincipalKind`: it names who executes an operation. Provenance names the source |
| **Effective access computation** (hierarchy, inheritance) | `IamEffectiveAccess.Compose` is the single place (§7c) | Expansion happens there. Anti-escalation evaluates the complete resulting effective access, by the §7c rule |
| **Management policies** (whom, which roles, scopes and assignments an administrator may inspect or change) | `iam.access.manage` and `iam.access.read` are unscoped. All commands and queries pass `AntiEscalationGuard` or `IamReadSide` | A policy is an extra check that can only narrow, combined as AND with the permission and anti-escalation. It covers reads and revocations. **Do not add a dimension to the existing `iam.*` permissions:** under DEC-04, existing grants would stop applying |
| **Several access sources** (IAM and an HR system) | Exactly one `IAccessProvider`; `UseNevoIam()` registers IAM's | One composing provider over named sources. **Normalize each source separately, then take the union of the grants.** Concatenating raw sources is unsafe: the normalizer merges roles with the same id, so two systems' `admin` roles would add up. If any source fails, resolution fails. Anti-escalation and inspection must see the combined access |
| **More IAM modules** (persistence, permissions, operations) | The module hooks of `IamBuilder` are internal, `IIamModelContributor` is for NEvo.Iam modules, and management permissions must come from IAM assemblies. `NEvo.Iam.Identity` is the first consumer | Open these hooks as one module contract once a second real module exists. An external module must not be able to remove audit, transaction or anti-escalation rules, or to make its permissions join `iam-administrator` on existing databases without a proposal (R-S7) |
| **Role identity and partitions** (roles per tenant or other owner) | `RoleId` is one global, opaque string key | Identify a role by a partition and an id, and give current roles the default partition. Add the partition as its own column and field. No code may parse meaning out of `RoleId`. An assignment may use only roles of its own or the shared partition |
| **Large scope sets and hierarchies** | Constraints are value sets translated to `IN` | A new constraint kind (a subtree, or a reference to a stored set) is a deliberate core change: algebra, coverage check, predicate, storage and wire form together. Unknown kinds already fail closed (§7c), and a remote reader must reject a kind it does not know |

**Simple applications stay simple.** Every extension is opt-in and lives in its own package
or registration. Levels 1–3 keep their current API and defaults, and an application that
installs nothing meets none of these concepts.

## Failure & transaction semantics

| Situation | Result | HTTP via Messaging.Web |
|---|---|---|
| No identity, requirement present | `Left(IdentityUnavailableException)` (an `UnauthorizedAccessException`) | 403 (401 comes from the endpoint's own `RequireAuthorization`) |
| No applicable grant, or the scope check fails | `Left(PermissionDeniedException)` with the `PermissionId` only (no resource data) | 403 |
| Provider failure or unavailable, subject unsupported, on first resolution **or on refresh of an expired snapshot** | `Left(AccessResolutionException)` at the authorization operation that needed it (lazy). Not memoized, expired grants never used, never allow. Rolls back any open transaction (§3a). | 500 |
| Snapshot older than `AccessSnapshotMaxAge` | No failure by itself: refreshed on next use, and the operation is evaluated with the refreshed data | n/a |
| Authenticated message without requirements while the provider is down | Runs normally, with no provider call | n/a |
| Absent row, or row inaccessible through `AuthorizedQuery` | Application `Left(ResourceNotFoundException-derived)` | 404 |
| `KeyNotFoundException` or any other non-authorization `Left` | Unchanged generic handling | 500 |
| Inbound `nevo-auth-*` header with authorization installed | `Left(DelegationRejectedException)` before processing | 403 |
| Missing binding, `Query`/`IsAllowedAsync` on a point-only permission, an invalid shape or selector (operator not allowlisted, an extra root outside a predicate), a bulk terminal on a non-mutation-safe recipe, a bulk update writing a protected member or an unprovable one (§3b), a query provider without an executor, a bulk call on LINQ-to-objects, a handle used when its frame is not the current frame (ended or switched), unregistered permission used | **throws** `AuthorizationConfigurationException` (programmer error, per coding conventions) | 500 |
| Registry duplicates or invalid ids, an attribute referencing an unregistered permission, local-RBAC diagnostics in strict mode | Startup failure (options validation on start) | n/a |
| Guard violation (actual invocation only; the guard sits inside the handler inbox) | `Left(ScopedAccessNotEnforcedException)`. Rolls back the handler transaction and a joined message transaction. The handler inbox is not registered. | 500 |
| A role was changed by a concurrent operation after this one read it (§7d) | `Left(IamConcurrencyConflictException)`. Rolls back the whole operation, including its audit records; one `Failed` record with `concurrency-conflict`. Never retried by the engine | 500 |
| Hosts starting together write the same catalog, role or proposal rows (§7e) | The loser rolls back and repeats the complete synchronization, at most 5 attempts. Then, or for any other failure, the host start fails with the database error | n/a |
| A system-role upgrade is pending without a matching approval (§7e) | The role is unchanged, a Warning names the version, and the host starts | n/a |
| A user without `amr=mfa` uses an IAM management operation outside Development (§7f) | `Left(PermissionDeniedException)`, from the first request after the grant; one `Denied` record | 403 |
| A message is handled in a transaction on a different connection, and its EF inbox is registered for another store (§7g) | The inbox takes no part, and the message is not deduplicated | n/a |
| A client is registered or changed with a redirect URI the host does not trust (§7f) | Validation failure, nothing stored; one `Failed` record with `redirect-not-trusted` | 500 |
| An existing client with an untrusted redirect URI is used (§7f) | OAuth error from the server itself, never a redirect to that URI; a Warning, no audit record | n/a |
| An enrollment code is wrong, expired, used, replaced, or no longer covered by its issuer (§7f) | `Left` with `EnrollmentNotAuthorized`. The failure counter and the audit record commit | n/a |
| Cancellation | `OperationCanceledException` propagates unwrapped as `Left` (consistent with `TransactionExceptions.cs:12`) and is not memoized | n/a |

**Transactions.**
- **In messaging,** the authorization context (frame and identity) is established at
  message stage 300 without a provider call. Snapshot resolution and refresh are **lazy**
  (DEC-09). They can therefore run inside an open message or handler transaction. §3a
  analyses this as a separate concern, and owner decision 5aa1d9eb defers remote-provider transaction policy to Level 4.
- Requirement enforcement (handler stage 200) runs **outside** the handler transaction and
  inbox, but **inside** the message transaction and inbox when the message boundary opened
  one.
  - A denial returns `Left`, which rolls back the message transaction including its inbox
    registration. A later redelivery with a granted identity can therefore still process
    the message.
  - A denial is not transient, so it is not retried.
- The full nesting, retry and denial table is in §2.
- Resource checks run inside the handler transaction. **TOCTOU guarantee:** the resource
  is loaded through an `AuthorizedQuery` terminal within the transaction, and the entity's optimistic
  concurrency token (when configured) detects concurrent scope changes at save time.
  Without a concurrency token the guarantee is the database isolation level. This is
  documented.
- IAM, Identity and OpenIddict writes and their success audit records commit atomically
  in one coordinator transaction on `IamDbContext` (store `"nevo-iam"`). Failure audit
  uses an independent, audit-only unit of work, written once from the owning boundary's final
  outcome; an uncertain commit is recorded as `OutcomeUnknown`, never as rolled back. There is no atomicity with business contexts (§7b,
  DEC-18).

## Documentation & verification impact

**Documentation** (part of delivery):

| Document | Change |
|---|---|
| `docs/development/architecture-overview.md` | Module map: authorization maturity, the three `NEvo.Iam*` packages |
| `docs/development/transaction-model.md` | Rewritten around `NEvo.Transactions`: one engine and one policy model for both paths, convention defaults, direct `ITransactionalExecutor` with the §2b usage examples, composition in both directions, retry in the engine, and the lifecycle observer as a library extension point (§2b) |
| new `docs/reference/packages/NEvo.Transactions.md`; `NEvo.EntityFramework.md` and `NEvo.Messaging.EntityFramework.md` updated | The package, the provider move and the registration |
| new `docs/usage/audit.md`; new `docs/reference/packages/NEvo.Audit.md`, `NEvo.Audit.EntityFramework.md`, `NEvo.Messaging.Audit.md` | The audit packages (audit.md §12) |
| `docs/development/package-boundaries.md` | New graph and nodes. OpenIddict and Identity are allowed only in `NEvo.Iam.Identity`. Among the authorization packages, EF Core is allowed only in `NEvo.Authorization.EntityFramework` and `NEvo.Iam*`. |
| Authorization collection docs | The handle-free common path (`For<P>().Query(..).Where(..)…`), typed operators as `Then` steps, `Option` terminals and `RequireSome`, the advanced handle, `Query`/`Then`/terminals, shape rules, supported providers and executor contract, why no `IQueryable` is returned, lazy-loading caveat (§3b) |
| `docs/development/message-context.md`, `messaging-pipeline.md` | `AuthorizationFeature`, reserved headers, stripping, the inbound policy, stage placement |
| `docs/development/extension-points.md` | `IExecutionLifecycleObserver`, `ITransactionProvider`, `IAccessProvider`, `IExecutionIdentitySource`, `IInboundHeaderPolicy`, scope bindings and conditions |
| `docs/usage/authorization.md` | Rewritten: definitions, registration, message, handler and direct checks, the Invoice scenarios, local roles, IAM. Built from the compiled samples (api-draft examples §1–§7) |
| new `samples/NEvo.Documentation.Samples` (or a `tests` project) | The api-draft consumer examples as compiled code (F11). Usage docs reference it, so the examples cannot drift |
| `docs/usage/choosing-packages.md`, `example-app-walkthrough.md` | Rewritten for the new example |
| `docs/reference/packages/NEvo.{Authorization,Messaging.Authorization,Web.Authorization,Messaging,Messaging.Web,Messaging.EntityFramework}.md` | Updated |
| new `docs/reference/packages/NEvo.Iam.md`, `NEvo.Iam.Web.md`, `NEvo.Iam.Identity.md` | New. `NEvo.Iam.md` and `NEvo.Iam.Identity.md` document the single `IamDbContext` boundary, the registration, the rejected configurations, the guard, the success and failure audit paths, and that the login UI must use `IIamSignInService`/`IIamAccountSelfService` (§7b) |
| `docs/usage/authorization.md` (IAM deployment section) | The supported persistence: a relational provider, the IAM database same as or separate from business data, migrations, no business use of `IamDbContext`, no IAM/business atomicity, IAM commands dispatched as their own messages, failure-audit monitoring (`nevo-iam-audit` health, counter) |
| new `docs/development/iam-extensibility.md` | The direction, marked as not built: the five separate concepts and the trusted execution context (§8a), the extension requirements and their constraints (§9), and the effective-access rule for contributors (§7c) |
| `NEvo.Iam.md`, `docs/usage/authorization.md` (IAM section) (§7d) | The role concurrency boundary, the conflict and how to repeat a command, `READ COMMITTED` as the minimum, the `Revision` column in the host's migration |
| `NEvo.Iam.md`, `docs/usage/authorization.md` (IAM section) (§7e) | Starting several hosts together, the bounded repeat and its audit records; the system-role upgrade: how to find the version, approve and verify it. The limitations "a proposal nobody can apply" and "concurrent first start" are removed |
| `NEvo.Iam.Identity.md`, `docs/usage/authorization.md` (IAM section) (§7f) | Trusted redirect URIs: configuration, native exceptions, changing the list, and that clients with automatic consent are trusted first-party applications; the recovery flow step by step and the separate channel for the code; the lockout and session rules; that management access needs `amr=mfa`, what an external identity provider must send, and that a service client is not affected (also in `NEvo.Iam.md`). The limitations "no management command issues a code" and "a password-only session outlives a new grant" are removed |
| `NEvo.Messaging.EntityFramework.md`, `docs/usage/inbox-outbox.md`, `docs/development/inbox-outbox.md`, `NEvo.Iam.md`, `docs/usage/example-app-walkthrough.md`, `WALKTHROUGH.md` (§7g) | The inbox and a transaction on another connection, and what is not deduplicated. The workaround `BusinessInbox` is removed |
| `docs/project/known-issues.md` (§7g) | Remove "An inbox in a business database breaks embedded IAM commands". The entry about client-credentials authentication stays; it is separate work |
| `NEvo.Iam.Identity.md`, `docs/development/testing-strategy.md`, `docs/development/local-setup.md`, `docs/development/coding-conventions.md` (§7g) | The counter on a password change, the `system` issuer, the new place of `ExampleHostTests` and how to run it on SQL Server, `IEventStreamStore` |
| `docs/development/architecture-overview.md`, `persistence-development.md` (§7d) | The invariant and the rule for later operations that change a role's permissions or assignments |
| `docs/development/testing-strategy.md`, `local-setup.md` (§7d) | The SQL Server tests: `NEVO_TEST_SQLSERVER`, LocalDB, when they are skipped, and the CI service |
| `docs/project/known-issues.md` | Remove "PermissionName not checked", "validator-type check disabled" and "500 not 403". Update the ServiceB entry. |
| `docs/decisions/ADR-0002-authorization-model.md` | New: DEC-01, DEC-03, DEC-08 |

**Verification** (`dotnet build`, `dotnet test`):

| Test group | Covers |
|---|---|
| Defect regression | AC1. AC2 via R1, R2, R3, R4, R5 and R8. R6–R7 are not applicable under D1. |
| Normalizer property and table tests | AC4: correlated dimensions, narrowing, undeclared and missing dimensions, empty sets, `Unrestricted` |
| Dual-path test matrix (SQLite) | AC5: the same data through `AuthorizedQuery` terminals (EF executor) and `IsAllowedAsync` (compiled), including nulls and nested navigation |
| Invoice reference scenario | AC5, AC6: the same handlers under claims roles, subject-keyed local roles and embedded IAM |
| Startup validation | AC7 |
| Catalog sync | AC7: idempotency, `Missing`, no auto-grant |
| IAM management | AC8: anti-escalation, audit, distinct `user:x` / `service:x` subjects |
| Effective access (§7c) | E1–E5: enforcement, inspection and candidate evaluation agree; additivity; a single computation; unknown constraint kinds fail closed |
| Role concurrency (§7d) | C1–C8: the race on SQL Server in both orders, with bootstrap and template proposals; fail-closed rollback with audit; no engine retry; every participant advances the revision |
| Host startup (§7e) | S1–S4: hosts starting together on a fresh and on an existing database, unrecognized failures, bounded attempts. U1–U8: the approved system-role upgrade, its replay, atomicity, races and strict anti-escalation for administrators |
| Identity hardening (§7f) | H1–H18: lockout across both factors, no management access without MFA from the moment of the grant, sessions older than a privilege, trusted redirect URIs at registration, change and use, MFA recovery codes |
| Follow-ups (§7g) | H19–H22, I1–I3, T26 in its own process: counter on a password change, Identity permissions without the module, `system` issuer, the inbox and other stores |
| Bootstrap | AC8: first start, restart after revocation (no re-assign), new-nonce recovery, an IAM management permission in the bootstrap grants rejected (no state, one failure audit), concurrent hosts (one run with its assignment, grants and success audit entries exactly once) |
| Transactional execution foundation (§2b) | F1–F11 (F11: the compiled consumer samples): Messaging regression, direct and Messaging equivalence (including retry), ownership, nesting, composition in both directions, strict AbortOnly, rollback, cancellation, the closure-overload guard, shared defaults and policy, final-outcome observation, package independence, single engine |
| Audit packages (audit.md §10) | A1–A15: IAM suite on NEvo.Audit, a non-IAM log, automatic change events, required operations, two logs, command convention, denial, retry preservation, reconciliation, failure-store outage, append-only, authorized reading, package independence, foundation refinements (outcome-tree helper, per-scope entries, commit ownership), compiled examples |
| IAM persistence and transaction boundary (§7b) | T1–T31 on a SQLite file database with real transactions and fresh-scope checks: atomic success audit, final-outcome failure audit (flushed write, retry, commit fault and uncertain commit, nested and joined), per-operation completeness, audit-only mode, lockout and post-commit cookie issuance, per-execution DML enforcement with a warm query cache, denial and inbox duplicate under a message transaction, retries with nested operations, uncertain-commit reconciliation by id, MFA two-step session issuance, flush-at-boundary completeness, parallel siblings and RequiresNew outcomes, independent child outcomes preserved across parent retries, protocol DML binding, host UI MFA flow |
| Messaging.Web | AC9: 403 for `UnauthorizedAccessException`, 404 for `ResourceNotFoundException` (absent and inaccessible rows), 500 for `KeyNotFoundException` and other errors, on `/dispatch`, command and query endpoints |
| Lazy resolution and refresh (DEC-09) | With the message transaction enabled: no provider call for messages without requirements (provider down still succeeds); one resolution on first need, reused across retry and nested commands; an expired snapshot is refreshed and evaluated with new grants; a failed refresh fails closed and rolls back the transaction and inbox row |
| Frames | Nested `Begin` scopes before expiry keep separate memos; claim-derived roles isolated; outer memo restored after dispose |
| Freshness boundary and collection execution (§3b) | The clock-controlled table, steps 1–21: the handle-free common path and `Option` terminals (21), unchanged grants after expiry, revocation, provider failure, repeated execution, frame switch, reader lifetime and cancellation, no deferred escape, empty source, server-side composition (paging, count, sum, grouped aggregate, bulk delete/update), LINQ-to-objects and unsupported providers, `MoveInvoice`, shape allowlist rejection before execution, mutation shapes, bulk-setter policy, model-aware proof (different mappings, shadow FKs, shared columns), separate-assembly executor translating both setter forms, whole-path column proof (table splitting, self-reference, collection segments, computed columns, triggers, views, non-relational) |
| Conditions | A false kind-2 or kind-3 condition denies on the message path, on `EnsureAsync`, and (kind-2) on `AuthorizedQuery` terminals, for scoped and unscoped permissions |
| HTTP kind resolution | §1a rules, including RFC 9068 client-credentials tokens |
| Identity setup | AC10: flows enabled and disabled, key requirement outside Development, token claim content |
| Package-reference check | AC11: test or CI script over csproj references |
| Guard | Inside the handler inbox. First delivery with an unchecked scoped invocation rolls back and is not inbox-registered. A duplicate delivery stays `Right`. A checked invocation passes. An unchecked sibling is rolled back even when another sibling, a nested message or a previous retry attempt consulted the same permission. |
| Cancellation and provider failure | AC3 |
