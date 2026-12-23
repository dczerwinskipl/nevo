# Reference example on embedded IAM, completed samples and package-boundary verification

Replaces `reference-example-iam-full`, with the same scope plus what the identity hardening
(architecture §7f, DEC-29 to DEC-33) needs in the example, and the update of two vulnerable
example packages (note bba2473b). It includes the NEvo.Audit package rules (DEC-22) in the AC11 check. Also delivers the
last part of the compiled samples (F11; the audit examples of `audit.md` §11 were added by
`audit-foundation`). Completes the reference example (R-I9, AC6 c, AC10, AC11).

**Owner decision DEC-17** (explicit bootstrap grants): the example shows how business access is
established in embedded IAM. The bootstrap configuration grants the administrator subject the
invoice permissions explicitly, and that administrator then gives the accountant scoped access
through normal IAM management commands. Anti-escalation applies to those commands.

## Scope

- Add a third mode, `embedded-iam`, to the `Authorization:Mode` switch from
  `legacy-removal-and-invoice` (api-draft "Composition: level 3" and §7 `EmbeddedIam`):
  - `UseNevoIam()`;
  - `AddNevoIam` with a host-chosen provider and host-generated migrations;
  - role template `accountant`;
  - `MapNevoIam()`;
  - a bootstrap administrator from configuration, with `Iam:Bootstrap:Grants` listing the
    invoice permissions (`invoices.read`, `invoices.create`, `invoices.update`,
    `invoices.approve`; no `invoices.delete`, matching the scenario).
  Handlers stay unchanged.
- **Samples (F11, last part):** add the `EmbeddedIam` registration and `MapNevoIam()` of
  api-draft §7 to the samples project, so it holds all of §0–§7. It builds with warnings as
  errors and uses application namespaces only.
- The walkthrough's embedded-IAM sequence:
  1. start with the bootstrap settings;
  2. the administrator signs in (MFA outside Development);
  3. the administrator calls `AssignRole` for the accountant with the `accountant` role
     scoped to companies A and B, with restrictions (create/update A, approve B);
  4. the accountant runs the scenario.
  It also shows that granting `invoices.delete` is refused, because the administrator does
  not hold it.
- **Trusted issuer for `embedded-iam`:** the NEvo.Iam.Identity host from
  `identity-protocol-host`, with the reference login UI of `identity-sign-in-mfa`. Its MFA
  two-step end-to-end test (T26) belongs to that Task. Tokens carry `sub` and
  `principal_kind`, and access comes only from the IAM store. `local-roles` mode may also accept
  this issuer, configured as an additional trusted authority. `claims-roles` keeps its
  role-claim issuer (the user-jwts key in Development, a configured external issuer otherwise),
  because NEvo.Iam.Identity emits no role claims.
- **Identity hardening in the example (§7f):**
  - the identity host lists the redirect and post-logout URIs of its clients in
    `Iam:Identity:TrustedRedirectUris`, also in Development, so the example shows the production
    setting (DEC-32);
  - the bearer APIs with embedded IAM receive `amr` from the token, and the walkthrough says that
    management calls need a sign-in with MFA outside Development (DEC-31);
  - the walkthrough enrolls the first administrator with the bootstrap enrollment code (DEC-29) and
    links the recovery flow (DEC-33).
- **Vulnerable example packages (note bba2473b):** update
  `OpenTelemetry.Exporter.OpenTelemetryProtocol` (service defaults) and `YamlDotNet` (AppHost) to
  versions without the reported advisories, as the deferred list of `decisions.md` allows for these
  two packages only.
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
  - `NEvo.Transactions` references only `NEvo.Core` and the DI, logging and options
    abstractions, and neither it nor `NEvo.EntityFramework` references `NEvo.Messaging*`;
  - no package outside `NEvo.Iam*` references `NEvo.Iam*`;
  - `NEvo.Audit` references only `NEvo.Transactions`, `NEvo.Authorization` and the
    HealthChecks abstractions (never EF, ASP.NET or Messaging);
    `NEvo.Audit.EntityFramework` → `NEvo.Audit`, `NEvo.EntityFramework`;
    `NEvo.Messaging.Audit` → `NEvo.Audit`, `NEvo.Messaging` (`audit.md` §2);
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
  - `embedded-iam` uses tokens from an in-test NEvo.Iam.Identity host. Bootstrap grants the
    administrator the invoice permissions, and the administrator then assigns the accountant
    through the IAM management endpoints, with exactly the scoped assignment above.
  The same handlers pass in every mode (AC6 a–c).
- Embedded-IAM delegation through the example: the administrator's attempt to grant
  `invoices.delete` → 403 and audited.
- `embedded-iam` outside Development: the same management call with a token of a password-only
  session → 403; with a token of an MFA session → success.
- ServiceB `/dispatch`: no token → 401, user token without the permission → 403, service
  client-credentials token → success.
- The package-reference check above, plus: no business module or example handler references
  `IamDbContext`, and the IAM database can be configured as a separate database from the
  business data (the example uses a separate SQLite file or connection string for IAM).
- **F11 complete:** the samples project builds with all of §0–§7; the earlier runtime sample
  checks (§3–§6 on SQLite) still pass.

## Docs

- Example walkthrough files inside `examples/ExampleApp`. The durable guides are updated in
  `docs-auth-iam-complete`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`; `nevo-specflow docs check` if `docs/` changed.
- `dotnet list NEvo.sln package --vulnerable --include-transitive` reports nothing, or the report
  names what remains and why.
