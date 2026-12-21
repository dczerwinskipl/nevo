# Authorized query recipes, shape validation, executor contract and bulk-setter policy core

Collection filtering core in `src/NEvo.Authorization` (DEC-07, R-F8, R-F9; architecture §3b and §5).
No EF reference.

## Scope

- `PermissionAccess.Query<T>(IQueryable<T>)` returning `AuthorizedQuery<T>`: grant-free, immutable
  recipe; executor chosen from `source.Provider` (no executor → `AuthorizationConfigurationException`
  naming the provider type); missing binding or kind-3 condition → throws.
- `Then<TOut>` shape validation before any snapshot or I/O (architecture §3b rules 1–5): chain form
  with the parameter used exactly once; closed operator allowlist plus executor pass-through
  operators; explicit rejections; additional `IQueryable` roots only in `Where`/`SkipWhile`/
  `TakeWhile` predicates; mutation-safe flag.
- Closed terminals (`ToListAsync` → buffered `List<T>`, `FirstOrDefaultAsync`,
  `SingleOrDefaultAsync`, `CountAsync`, `LongCountAsync`, `AnyAsync`, `Sum/Min/Max/AverageAsync`
  with validated selectors, `ExecuteDeleteAsync`, `ExecuteUpdateAsync`). Each terminal is one
  authorization operation: frame check → fresh snapshot → `Where(P)` on the root first → spliced
  shapes → terminal operator → executor. Provider errors returned as `Left` after disposal.
- `IAuthorizedQueryExecutor` (contract documented on the interface) and the built-in
  `EnumerableQueryExecutor` (LINQ-to-objects, no bulk).
- Update plan: `AuthorizedUpdateSetters<T>`, immutable `AuthorizedUpdatePlan<T>` (internal
  constructor; empty plan or duplicate targets throw; value expressions validated),
  `AuthorizedAssignment<T>`, `AuthorizedAssignmentKind`, `IAuthorizedAssignmentVisitor<T,TResult>`.
- Bulk-setter policy core: `ProtectedPath` computation for every binding selector and kind-2
  condition of `(p, T)` (whole member chains, nested-lambda segments, `Unanalyzable` reasons);
  `UpdateDisjointness`; call `ProveUpdateDisjoint` before the frame check, snapshot and any I/O;
  only `Proven` proceeds; an exception from the proof counts as `Unprovable`.
- Every terminal records usage through the seam for the guard.

## Out of scope

The EF Core executor and its relational proof (`authorization-entityframework-executor`).

## Tests

- Clock table rows 3–8, 10, 11 and 13 with `EnumerableQueryExecutor` (architecture §3b).
- Row 10: reflection test that no public member exposes `IQueryable`, lazy sequences or
  enumerators; parameter-escape shapes rejected.
- Row 15 and 16 rejections that need no database (rejected before snapshot resolution: provider
  spy records no call).
- `ProtectedPath` extraction table: single member, whole navigation chain, collection segment,
  each `Unanalyzable` case.
- Row 19: a test executor in a **separate test assembly** (for example
  `tests/NEvo.Authorization.TestExecutor`, referencing only the public `NEvo.Authorization` API)
  receives both setter forms through the visitor, cannot construct or alter a plan, and an
  `Unprovable` result or a throwing proof rejects before its `ExecuteUpdateAsync` is called.

## Docs

- `docs/reference/packages/NEvo.Authorization.md`: `Query`/`Then`/terminals, shape rules, executor
  contract, why no `IQueryable` is returned, bulk-setter policy, lazy-loading caveat.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
