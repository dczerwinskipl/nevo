# NEvo.Authorization.EntityFramework: EF Core executor with relational update proof

New project `src/NEvo.Authorization.EntityFramework` (DEC-10), referencing `NEvo.Authorization`
and `Microsoft.EntityFrameworkCore.Relational` (latest stable 10.0.x, DEC-13; NuGet audit
enabled). Add it to `NEvo.sln`.

**Dependency approval:** the `Microsoft.EntityFrameworkCore.Relational` reference is
owner-approved (DEC-10; decision request 9ebf31ff resolved). The project references nothing else
from EF Core directly. Relational is provider-neutral, and the package must not reference a
database provider (SQLite is a test-only dependency).

## Scope

- `AddEntityFrameworkQueries` registering `EntityFrameworkQueryExecutor` for EF Core
  `IAsyncQueryProvider` sources:
  - lists via `AsAsyncEnumerable` with `await using`, buffered into `List<T>`; scalars via
    `IAsyncQueryProvider.ExecuteAsync`; reader and command disposed before the task completes,
    also on exception and cancellation;
  - pass-through operators: `AsNoTracking`, `AsNoTrackingWithIdentityResolution`, `AsTracking`,
    `AsSplitQuery`, `AsSingleQuery`, `Include`, `ThenInclude`, `TagWith`; `IgnoreQueryFilters`
    and `FromSql*` stay rejected;
  - bulk via `ExecuteDeleteAsync` / `ExecuteUpdateAsync`, translating the plan through the visitor
    onto EF Core 10 `UpdateSettersBuilder<T>.SetProperty` overloads.
- `ProveUpdateDisjoint` exactly per architecture §3b "Model-aware proof by the executor": mapping
  from the source's `EntityQueryRootExpression.EntityType`; every step of every protected path
  resolved to relational `IColumn`s (scalars, reference and collection navigations incl. shadow
  FKs and principal keys, owned and complex types); write set from assignment targets incl.
  `EF.Property`; column-intersection decision; every listed `Unprovable` case (views/SQL
  queries/functions, computed or on-update columns, declared triggers, non-relational provider,
  unresolved members, any metadata exception). No I/O.

## Tests (new project `tests/NEvo.Authorization.EntityFramework.Tests`, SQLite)

- Clock-controlled table rows 1–20 that need EF (architecture §3b), including reader lifetime and
  cancellation with a command/reader interceptor (row 9), server-side SQL composition (row 12),
  shape allowlist acceptance on SQL (row 15), mutation shapes (16), bulk-setter policy (17),
  model-aware proof across contexts (18) and whole-path proof (20: table splitting,
  self-reference, collection segment, computed column, trigger, view, InMemory source).
- Dual-path matrix (AC5 part): the same data through `AuthorizedQuery` terminals and
  `IsAllowedAsync` agree, including null members and nested navigations.
- AC3: an unsupported filter fails explicitly; provider down → `Left`, no SQL sent.

## Docs

- New `docs/reference/packages/NEvo.Authorization.EntityFramework.md` (frontmatter per
  `docs/templates/package-doc-template.md`): executor, supported operators, bulk-setter proof and
  its documented limits (triggers or computed columns outside the EF model, raw SQL).

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
