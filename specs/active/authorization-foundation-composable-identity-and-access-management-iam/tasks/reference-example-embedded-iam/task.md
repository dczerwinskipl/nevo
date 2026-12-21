# Reference example on embedded IAM and package-boundary verification

Completes the reference example (R-I9, AC6 c, AC10, AC11).

## Scope

- Add the embedded-IAM composition to the Invoice reference of
  `replace-legacy-authorization-and-invoice-example` (api-draft "Composition: level 3"):
  `UseNevoIam()`, `AddNevoIam` with a host-chosen provider and host-generated migrations, role
  template `accountant`, `MapNevoIam()`, bootstrap administrator from configuration. Handlers stay
  unchanged.
- Use the identity host from `iam-identity-openiddict` for tokens. ServiceB's `/dispatch` requires
  authorization with a service client-credentials token; calls from ServiceA use client
  credentials.
- Update the Aspire orchestration (`examples/ExampleApp/NEvo.ExampleApp.Orchestration`) for the
  changed hosts.
- AC11 package-reference check: a test (or a script run by `dotnet test`) over the `src` csproj
  files asserting:
  - `NEvo.Authorization` references only `NEvo.Core`;
  - no package outside `NEvo.Iam*` references `NEvo.Iam*`;
  - EF Core among the authorization packages only in `NEvo.Authorization.EntityFramework` and
    `NEvo.Iam*`; ASP.NET Core only in `NEvo.Web.Authorization`, `NEvo.Iam.Web`, `NEvo.Iam.Identity`;
    OpenIddict and Identity only in `NEvo.Iam.Identity`;
  - `NEvo.Messaging.Web` and `NEvo.Messaging.EntityFramework` do not reference authorization;
  - a level-1 app (local definitions and local roles) starts without IAM, a database for access,
    Redis or a broker.

## Tests

- AC6 (c): the AC5 Invoice scenario passes unchanged under embedded IAM, with grants assigned via
  the IAM management commands.
- The package-reference check above.

## Docs

- Example walkthrough files inside `examples/ExampleApp`. The durable guides are updated in
  `document-authorization-and-iam`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`; `nevo-specflow docs check` if `docs/` changed.
