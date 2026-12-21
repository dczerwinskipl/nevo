# Reference example on embedded IAM and package-boundary verification

Completes the reference example (R-I9, AC6 c, AC10, AC11).

**Open owner decision:** decision request 6ac9d05c (authority of the bootstrapped
administrator over business permissions) decides how the example gives the accountant invoice
grants through IAM. Implement the owner's decision. Do not choose an option yourself; if it is
still open, stop at that point and report.

## Scope

- Add a third mode, `embedded-iam`, to the `Authorization:Mode` switch from
  `legacy-removal-invoice-example` (api-draft "Composition: level 3"):
  - `UseNevoIam()`;
  - `AddNevoIam` with a host-chosen provider and host-generated migrations;
  - role template `accountant`;
  - `MapNevoIam()`;
  - a bootstrap administrator from configuration.
  Handlers stay unchanged.
- **Trusted issuer for `embedded-iam`:** the NEvo.Iam.Identity host from
  `iam-identity-openiddict`. Tokens carry `sub` and `principal_kind`, and access comes only from
  the IAM store. `local-roles` mode may also accept this issuer, configured as an additional
  trusted authority. `claims-roles` keeps its role-claim issuer (the user-jwts key in
  Development, a configured external issuer otherwise), because NEvo.Iam.Identity emits no role
  claims.
- ServiceB's `/dispatch` requires authorization with a service client-credentials token, and
  ServiceA calls it with client credentials.
- Update the Aspire orchestration (`examples/ExampleApp/NEvo.ExampleApp.Orchestration`) for the
  changed hosts, with one entry per mode.
- **Documented entry points:** a launch profile `embedded-iam` and a walkthrough section
  covering:
  - starting the identity host and the example;
  - bootstrapping the administrator (with MFA outside Development);
  - granting the accountant;
  - calling the endpoints.
- AC11 package-reference check: a test (or a script run by `dotnet test`) over the `src`
  csproj files asserting:
  - `NEvo.Authorization` references only `NEvo.Core`;
  - no package outside `NEvo.Iam*` references `NEvo.Iam*`;
  - among the authorization packages, EF Core appears only in
    `NEvo.Authorization.EntityFramework` and `NEvo.Iam*`;
  - ASP.NET Core appears only in `NEvo.Web.Authorization`, `NEvo.Iam.Web` and
    `NEvo.Iam.Identity`;
  - OpenIddict and Identity appear only in `NEvo.Iam.Identity`;
  - `NEvo.Messaging.Web` and `NEvo.Messaging.EntityFramework` do not reference
    authorization;
  - a level-1 app (local definitions and local roles) starts without IAM, a database for
    access, Redis or a broker.

## Tests

- **All three modes through their documented entry points.** One parameterized scenario
  starts the example host with the configuration values of each launch profile
  (`claims-roles`, `local-roles`, `embedded-iam`) and runs the AC5 Invoice scenario over
  HTTP:
  - `claims-roles` and `local-roles` use tokens from their configured issuers;
  - `embedded-iam` uses tokens from an in-test NEvo.Iam.Identity host, and grants are
    assigned through the IAM management commands by the bootstrapped administrator.
  The same handlers pass in every mode (AC6 a–c).
- ServiceB `/dispatch`: no token → 401, user token without the permission → 403, service
  client-credentials token → success.
- The package-reference check above.

## Docs

- Example walkthrough files inside `examples/ExampleApp`. The durable guides are updated in
  `document-authorization-and-iam`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`; `nevo-specflow docs check` if `docs/` changed.
