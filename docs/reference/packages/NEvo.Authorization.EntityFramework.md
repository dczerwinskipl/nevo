---
id: packages.nevo-authorization-entityframework
type: reference
title: NEvo.Authorization.EntityFramework
status: draft
dependencies:
  - NEvo.Authorization
summary: >
  EF Core query executor for NEvo.Authorization: runs authorized query recipes server-side and
  proves bulk updates cannot change the columns a permission's scope or conditions read.
read_when:
  - inspecting how authorized queries run on EF Core
  - inspecting the bulk-update (ExecuteUpdateAsync) proof
---

# NEvo.Authorization.EntityFramework

## Purpose

Supplies the EF Core `IAuthorizedQueryExecutor` for `NEvo.Authorization`. Keeping it in its own
package leaves `NEvo.Authorization` free of EF Core.

## Responsibilities

- `EntityFrameworkQueryExecutor`, selected for every source whose provider is an EF Core
  `IAsyncQueryProvider`.
  - Lists: `AsAsyncEnumerable` under `await using`, buffered into a `List<T>`.
  - Scalars: `IAsyncQueryProvider.ExecuteAsync`.
  - The reader and command are disposed before the returned task completes, also on exception
    and on cancellation.
- Shape pass-through operators (they do not change row membership): `AsNoTracking`,
  `AsNoTrackingWithIdentityResolution`, `AsTracking`, `AsSplitQuery`, `AsSingleQuery`, `Include`,
  `ThenInclude`, `TagWith`. `IgnoreQueryFilters` and `FromSql*` stay rejected.
- `AuthorizedQueryEntityFrameworkExtensions` (namespace `NEvo.Authorization.EntityFramework`): `AsNoTracking()` and
  `Include(navigation)` on recipes. Each is a validated `Then` step over the executor's pass-through operators, so the
  authorization `WHERE` stays first. `AsNoTracking` clears the mutation-safe flag, so a recipe that is bulk-deleted or
  bulk-updated is not shaped with it.
- Bulk operations: `ExecuteDeleteAsync` and `ExecuteUpdateAsync`. Both setter forms (constant and
  expression) map one-to-one onto `UpdateSettersBuilder<T>.SetProperty`.
- `ProveUpdateDisjoint`: the model-aware bulk-setter proof (below).

## When to use

When authorized queries run over `DbSet<T>` or other EF Core queryables.

## When not to use

LINQ-to-objects sources need no package: `EnumerableQueryExecutor` is built into `NEvo.Authorization`.

## Dependencies

References `NEvo.Authorization` and `Microsoft.EntityFrameworkCore.Relational` only; it references no
database provider. See `src/NEvo.Authorization.EntityFramework/NEvo.Authorization.EntityFramework.csproj`.

## Public surface

- `AddEntityFrameworkQueries(this NevoAuthorizationBuilder)` (namespace `NEvo.Authorization`).
- `EntityFrameworkQueryExecutor`.
- `AuthorizedQueryEntityFrameworkExtensions.AsNoTracking` and `.Include` (namespace `NEvo.Authorization.EntityFramework`).

## Configuration

The extension-point types the executor implements (`IAuthorizedQueryExecutor`, `AuthorizedUpdatePlan<T>`,
`ProtectedPath`, `UpdateDisjointness`, ...) live in `NEvo.Authorization.Extensibility`.

```csharp
services.AddNevoAuthorization(auth => auth
    .AddPermission<UpdateInvoices>()
    .AddScopeBindings<InvoiceBindings>()
    .AddEntityFrameworkQueries());
```

## Bulk-setter proof

`ExecuteUpdateAsync` is allowed only when the executor proves, without I/O, that no assignment
target writes a column that a protected path (a dimension binding or kind-2 condition of the
permission) reads. The proof runs when `ExecuteUpdateAsync` is called, before the frame check and
before any SQL.

- The mapping comes from the `EntityQueryRootExpression` of the source itself, so two contexts that
  map one CLR type differently each get their own decision.
- Every step of every protected path is resolved to relational columns: scalar properties,
  reference and collection navigations (foreign keys including shadow ones, and principal keys),
  skip navigations, owned and complex types.
- A column is identified by (schema-qualified table, column name), whichever entity type or
  navigation reached it, so table splitting and self-references land on the same identity.
- The write set comes from the assignment targets (CLR members or `EF.Property`); an intersection
  gives `Overlap`.
- It returns `Unprovable` for: an unanalyzable path, an unresolved member, a target without a table
  column, a root or path entity mapped to a view, SQL query or function, a source root that is raw
  SQL, a protected column that is computed or generated on update, a table with declared triggers,
  a provider without a relational model, and any metadata exception.

## Limitations

- Triggers, computed columns, defaults or procedures that exist in the database but not in the EF
  model are outside the proof, like raw SQL. Keeping them from changing protected columns is an
  application responsibility.
- Lazy-loading proxies load related data without an authorization filter.
- A non-relational provider (for example InMemory) is always `Unprovable` for bulk updates.

## Related packages

- [`NEvo.Authorization`](NEvo.Authorization.md)
- [`NEvo.EntityFramework`](NEvo.EntityFramework.md)

## Examples and tests

`tests/NEvo.Authorization.EntityFramework.Tests/` runs the executor, the proof and the typed consumer API
(typed operators, `Option` terminals, frame binding of request recipes, `AsNoTracking`/`Include`) on SQLite.
`examples/Concepts/NEvo.Examples.Concepts` holds the compiled consumer examples.
