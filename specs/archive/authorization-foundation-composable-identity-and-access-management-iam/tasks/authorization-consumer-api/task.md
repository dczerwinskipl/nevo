# Authorization consumer API refinement (DEC-21)

Applies the design-review 16 consumer-API refinement (DEC-21; architecture §3b "Common path
without a handle" and "Single results are `Option`"; api-draft "API audiences",
"NEvo.Authorization: authorizer and access", "NEvo.Authorization.EntityFramework",
"Consumer usage examples" §0–§4 and §7) to the authorization packages delivered by the
completed Tasks `authorized-query-core`, `authorization-ef-executor` and
`authorization-frames-and-point-checks`. The api-draft signatures are binding. The semantics
of recipes, the shape allowlist, the four terminal steps, DEC-09 freshness and the bulk-setter
policy do not change: this Task adds typed entry points over them.

## Scope

- **`PermissionRequest` (common path, no handle):**
  - `Query<T>(IQueryable<T> source)`: synchronous, no I/O, the same `AuthorizedQuery<T>` and
    the same configuration checks as `PermissionAccess.Query`. The recipe is **bound to the
    frame current when `Query` is called** (request-bound frame rule): executed under another
    innermost frame it throws `AuthorizationConfigurationException`; created without an
    identity it is still returned, and each terminal returns
    `Left(IdentityUnavailableException)` with no SQL.
  - `IsAllowedAsync(resource)` next to `EnsureAsync` and `EnsureGrantedAsync`, each using the
    current frame and a fresh snapshot.
  - `PermissionAccess` stays as the advanced handle (early failure, grant inspection, frame
    pinning); its `Query` returns the same recipe.
- **Typed shaping operators on `AuthorizedQuery<T>`:** `Where`, `OrderBy`/`OrderByDescending`
  returning **`AuthorizedOrderedQuery<T>`** (`ThenBy`, `ThenByDescending`), `Skip`, `Take`,
  `Distinct`, `Select`, `GroupBy`, `SelectMany` (navigation only). Each operator **is** a
  `Then` step: the same quoted expression, the same allowlist validation (rules 1–5) and the
  same mutation-safe flag (`Where` keeps it, every other operator clears it). No method for a
  rejected operator; no `IQueryable`, enumerable, enumerator or `AsQueryable()`; query syntax
  works through the matching method names. `Then(shape)` stays for the remaining allowlisted
  operators.
- **`Option` terminals:** `FirstOrNoneAsync` and `SingleOrNoneAsync` (replacing
  `FirstOrDefaultAsync`/`SingleOrDefaultAsync`; >1 row → `Left(InvalidOperationException)`),
  `MinAsync`/`MaxAsync` → `Option<TValue>`, `AverageAsync` → `Option<double>` (and
  `Option<decimal>` for `decimal` selectors), `SumAsync` keeps `TValue` (empty → 0). A
  projected `null` element becomes `None`. Update the executor, tests and the package doc for
  the rename.
- **EF extensions** in `NEvo.Authorization.EntityFramework`
  (`AuthorizedQueryEntityFrameworkExtensions`): `AsNoTracking()` and `Include(...)`, each a
  validated `Then` step using the executor's pass-through operators.
- **`NEvo.Core`:** `EitherAsyncExtensions.RequireSome` overload for
  `Task<Either<TLeft, Option<TRight>>>` with the same semantics as the existing one, plus unit
  tests.
- **`NEvo.Authorization.Extensibility` namespace:** move exactly the extension-point types of
  the api-draft "API audiences" table (`IAccessProvider`, `AccessRequest`, `AccessSource`,
  `RoleDefinition`, `RoleAssignment`, `AccessProviderCapabilities`, `GrantNormalizer` and its
  results, `AccessSnapshot`, `AccessSnapshotMemo`, `IAuthorizationExecutionState(Provider)`,
  `IExecutionIdentitySource`, `IExecutionIdentityAccessor`, `IPermissionRegistry`,
  `ScopeConstraint`, `GrantProvenance`, `IAuthorizedQueryExecutor`, `AuthorizedUpdatePlan<T>`,
  `AuthorizedAssignment<T>`, `IAuthorizedAssignmentVisitor<T, TResult>`, `ProtectedPath`,
  `UpdateDisjointness`). `Grant` and the application types stay in `NEvo.Authorization`.
  Update every reference in `src`, `tests` and `examples` (including
  `NEvo.Messaging.Authorization`, `NEvo.Web.Authorization`,
  `NEvo.Authorization.EntityFramework` and `NEvo.Iam`).
- **Samples (F11, second part):** add api-draft examples **§0–§4**, **§6** (both nesting
  directions; `InvoiceImport` needs `CreateInvoice` from this slice), and the `LocalRoles`
  registration and `Endpoints` HTTP edge check of §7 (without `UseNevoIam`/`AddNevoIam`/
  `MapNevoIam`, which `reference-example-iam` adds) to the samples project created by
  `transactions-foundation`. Replace that Task's interim registration with `LocalRoles`.
  `AddHttpIdentity` and `RequirePermission<T>()` come from `web-authorization-http-identity`,
  which this Task depends on. The samples use application namespaces only and compile with
  warnings as errors.

## Tests

- **§3b query case 21** on SQLite (and the LINQ-to-objects executor where it applies): the
  typed chain produces the same SQL as the equivalent `Then` chain with the authorization
  `WHERE` first; a `PermissionRequest.Query` recipe created under frame A and executed inside
  `Begin(B)` → `AuthorizationConfigurationException`; no identity →
  `Left(IdentityUnavailableException)` and no SQL (command spy); `Where(..).ExecuteDeleteAsync`
  allowed, `OrderBy(..).ExecuteDeleteAsync` rejected before any I/O;
  `Select(x => x.Value).FirstOrNoneAsync` → `Right(Some(0))` for a value-0 row, `Right(None)`
  with no visible row, `Left(AccessResolutionException)` with the provider down; `MaxAsync` on
  an empty authorized set → `Right(None)`.
- Each typed operator is rejected or accepted exactly as its `Then` equivalent (allowlist
  rules 1–5, additional roots only in `Where`), and only `Where` keeps the mutation-safe flag.
- `AsNoTracking`/`Include` are accepted and translated; `IsAllowedAsync` on a request agrees
  with the handle's.
- `RequireSome` overload: `Some` → `Right`, `None` → `Left(onNone())`, `Left` passes through.
- The existing §3b table (steps 1–20) and the EF executor suite pass after the rename.
- **F11 (this Task's part):** the samples project builds with §0–§6 and the local-roles
  registration; §3 (read by id, `RequireSome` → 404) and §4 run on SQLite under local roles;
  §6 runs on SQLite and asserts one transaction in both nesting directions (`IssueInvoiceHandler`
  calling `InvoiceService`, and `InvoiceImport` dispatching `CreateInvoice`, where one failing
  line rolls back the whole import).

## Docs

- `docs/reference/packages/NEvo.Authorization.md`, `NEvo.Authorization.EntityFramework.md`:
  the handle-free common path, typed operators, `Option` terminals, the `Extensibility`
  namespace. `docs/development/extension-points.md`: the authorization extension points
  under their new namespace.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
- Search for `FirstOrDefaultAsync`/`SingleOrDefaultAsync` on recipes; none remain.
