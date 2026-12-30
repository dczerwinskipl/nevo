# Tell the caller their own rights in each module

Gap M1: no booking endpoint says what the signed-in user may do and in which hotels. The navigation of the UI depends on it (AC9, AC10).

## Scope

- R1 `GET /api/rooms/my-rights`, R2 `GET /api/availability/my-rights`, R3 `GET /api/reservations/my-rights`, exactly as in "R1 to R3: rights of the caller". Each module has its own message and types.
- They work in the monolith and in the services, in both role modes (`local-roles`, `claims-roles`).
- The route is a `MapGet` that dispatches the message, because `MapQueryEndpoint` cannot take a query without parameters. Nothing changes in `src/`.
- `docs/project/known-issues.md`: an entry about that limit of `MapQueryEndpoint` in `NEvo.Messaging.Web`: it answers 400, because ASP.NET binds the id and time of the message, and `ToHttpResult` is internal,
  so a route of one's own cannot translate errors in the same way. The two places that work around it: `IamEndpointRouteBuilderExtensions.cs` in `NEvo.Iam.Web`, and these routes. A change of the package is not
  part of this work.

**What must be right**

- No permission gives `{ "rights": [] }` with 200, never 403. No token gives 401.
- Several roles of one user are put together: one entry for each permission, each hotel once.
- A right for all hotels is `allHotels: true` with an empty `hotels`.
- `rooms.call` and the other permissions for services are not rights of a module and are not in the answer.

## Tests

Scenarios in every mode, for each of the three modules: one role, two roles in two hotels, no role, no token. All hotels: `admin` in the monolith.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check`
