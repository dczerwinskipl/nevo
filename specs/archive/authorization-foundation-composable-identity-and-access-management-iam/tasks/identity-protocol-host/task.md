# NEvo.Iam.Identity: Identity and OpenIddict on the IAM boundary, protocol server and identity host

Replaces `identity-server`, with the same scope, now after `iam-role-concurrency` (DEC-25,
§7d). On NEvo.Audit (`audit.md` §9, DEC-22), plus the owner's decision 90bf2fef on note 4e72c5c7 (protocol revocation without
relying on query tags). New project `src/NEvo.Iam.Identity` (DEC-10, DEC-13, DEC-16, DEC-18,
DEC-19, DEC-22; R-I5, R-I6, R-S9; architecture §1a, §7 "Identity", §7a, §7b and §2b). It
references `NEvo.Iam`,
`NEvo.Web.Authorization`, `OpenIddict.AspNetCore`, `OpenIddict.EntityFrameworkCore` and
`Microsoft.AspNetCore.Identity.EntityFrameworkCore`. Add it to `NEvo.sln` and enable NuGet audit.
Rate limiting, antiforgery and TOTP come from the ASP.NET Core shared framework and Identity, so
no further package is added. IAM operations are audited operations through
`IAuditedExecutor` (store key `"nevo-iam"`), and their events go through `IAuditLog`. They
have no transaction logic of their own. Admission on `IamDbContext` is the NEvo.Audit one
(`audit.md` §4.2) with `IamProtocolExemption` from `iam-on-audit`.

**Ordering:** this Task runs after `legacy-removal-and-invoice`, so no example consumer still
depends on the legacy `Identity.Api` issuer or its role claims when that issuer is replaced here.
Sign-in, self-service and the login UI are in `identity-sign-in-mfa`. Administrative account
and client management are in `identity-management-ops`.

## Scope

- **Dependencies (DEC-13):**
  - move every `OpenIddict.*` entry in `Directory.Packages.props` to the latest stable major
    that supports `net10.0` (confirm the version; 5.6.0 is not kept);
  - move `Microsoft.AspNetCore.Identity.EntityFrameworkCore` to the latest `10.0.x`;
  - migrate the OpenIddict API usage.
- **Persistence on `IamDbContext` (DEC-18, §7b):**
  - an `IIamModelContributor` for the Identity entities (`IamUser`, claims, logins, user
    tokens; no Identity roles) and for `ModelBuilder.UseOpenIddict<…>()`, all in schema
    `iam`, with no navigation into IAM management entities;
  - `AddNevoIamIdentity` registers `UserOnlyStore<IamUser, IamDbContext, string>` and the
    OpenIddict EF Core stores with `UseDbContext<IamDbContext>()`. The host does not call
    `AddEntityFrameworkStores` or `UseEntityFrameworkCore`;
  - **rejected configurations 1–2** (`IamPersistenceConfigurationException`): Identity or
    OpenIddict stores bound to another context or store, and OpenIddict's Quartz
    integration.
- **[hyp] checks first** (§7b), each recorded in the package doc:
  - OpenIddict EF stores open their own transaction only when `Database.CurrentTransaction`
    is null. If a store method begins or commits on its own, override it in a NEvo-derived
    store so that it joins the coordinator transaction;
  - the list of OpenIddict store methods that issue bulk DML in the pinned version is
    complete. Run every store operation and protocol flow under the NEvo.Audit admission
    rules (`RequireAuditedOperation`, `RejectRawSql`, `IamProtocolExemption`); an
    un-overridden bulk command fails the test.
- **Protocol revocation and pruning: owner decision 90bf2fef (note 4e72c5c7).** The finding:
  SQLite in EF Core 10.0.16 does not render `TagWith` for `ExecuteUpdate`, so today a tagged
  protocol `ExecuteUpdate` fails closed. The owner's instruction is binding:
  - keep the current fail-closed behaviour. Add **no** weaker source-and-table fallback.
    EF Core query tags are diagnostic metadata, not a provider-independent security contract;
  - **verify the actual OpenIddict revocation and pruning implementation** of the pinned
    version and its persistence requirements (which methods, which statements, which
    concurrency tokens);
  - **evaluate tracked entity updates with `SaveChanges`** for revocation: transaction
    atomicity in the coordinator transaction, concurrency guarantees (OpenIddict concurrency
    tokens) and acceptable performance (state the evaluated volumes). Tracked updates are
    attributed like every other IAM change, so they need no protocol permit;
  - **only if bulk DML is necessary** (for example pruning), evaluate an explicitly authorized
    operation mechanism that does **not** depend solely on provider-generated SQL comments,
    and that preserves the existing **operation-specific, single-use** authorization
    guarantee of `IamProtocolOperation`;
  - never silently downgrade the authorization boundary for a provider that omits query
    tags;
  - **verify against the actual supported relational providers** (at least SQLite and the
    providers the docs declare as supported; use Testcontainers or an equivalent only if the
    repository already supports it, otherwise state which providers were verified and how).
    Do not assume SQL Server or PostgreSQL render the tags;
  - no custom SQL parser and no speculative provider-specific infrastructure;
  - the mechanism lives in `IamProtocolExemption` (its `AllowsCommand` matching, or tracked
    updates that need no command permit). The `IAuditWriteExemption` interface and the
    generic admission rows do not change, and generic admission never relies on diagnostic
    tags (`audit.md` §9);
  - keep the regression test and the documented finding;
  - if no solution preserves the approved guarantees, **stop and raise a separate owner
    decision** with the verified alternatives and their trade-offs.
- **Protocol scope (§7b):**
  - `IamOpenIddictTokenStore` and `IamOpenIddictAuthorizationStore` derive from the OpenIddict
    EF stores and override `PruneAsync` and the bulk revocation methods, using the mechanism
    chosen above, inside one `IamProtocolOperation` permit where bulk DML remains;
  - `MapNevoIamIdentity` wraps the OpenIddict endpoints (authorize, token, logout,
    introspection, revocation) in `IamProtocolScope`;
  - NEvo's token-pruning hosted service replaces OpenIddict's Quartz pruning.
- **OpenIddict server, through `AddNevoIamIdentity(configuration, configure)` and
  `MapNevoIamIdentity()`:**
  - **flows:** authorization code with mandatory PKCE, client credentials and refresh token.
    Password and implicit flows are not enabled;
  - **keys:** configured signing and encryption certificates are required outside
    Development (startup fails otherwise); development certificates in Development;
  - **access tokens** carry `sub`, `principal_kind`, `name` (users only), `client_id`,
    `scope`, `aud`, `iss` and `exp`, and no roles or permissions. For client credentials:
    `sub = client_id` and `principal_kind = service`;
  - the authorize endpoint accepts only the application scheme. The two-factor scheme
    authenticates nothing;
  - rate limiting on the token endpoint; secure cookie defaults; deactivated accounts and a
    changed security stamp cannot obtain or refresh tokens.
- **Protocol-layer security audit:** client registration and client changes are written
  through `IAuditLog` inside audited operations. Use an internal client-registration
  operation that `identity-management-ops` exposes as commands.
- **Replace** `examples/ExampleApp/NEvo.ExampleApp.Identity.Api` with a host on
  `NEvo.Iam.Identity`:
  - protocol endpoints and keys;
  - no hardcoded roles, no `ShowPII`, no password flow, no ephemeral keys outside
    Development;
  - migrations regenerated with the host's provider.
  The login pages are added in `identity-sign-in-mfa`.

## Tests (new project `tests/NEvo.Iam.Identity.Tests`, SQLite file database, fresh-scope checks)

- **AC10:**
  - authorization code + PKCE works, and a request without PKCE is rejected;
  - client credentials works;
  - password and implicit grants are rejected;
  - startup fails outside Development without certificates;
  - token claims are exactly as listed.
- **Identity resolution:** a client-credentials token resolves to `Service(client_id)`
  through `AddHttpIdentity`; an authorization-code token resolves to `User(sub)`.
- **§7b:** T2, T4, T7 rows 1–2, T8, T9 and T30 (with the revocation mechanism chosen above:
  the protocol operation succeeds on every verified provider, and the user update and an
  unauthorized token update are still rejected before SQL).
- **Revocation on every verified provider:** token and authorization revocation and pruning
  succeed inside an IAM operation and are visible from a fresh scope; a concurrent change
  is handled per OpenIddict's concurrency contract; an untagged or unauthorized bulk
  command is still rejected (fail closed).
- **T17, OpenIddict revocation case** (the unrelated-`OperationId` case is in
  `iam-boundary-on-transactions`): inside an IAM operation, a real token or authorization
  revocation through the derived store with **no** success audit record of the operation's
  own `OperationId` → `Left(AuditRecordMissingException)`. A fresh scope with a new
  `IamDbContext` shows the tokens and authorizations unrevoked (status unchanged), and the
  coordinator issued no `COMMIT`. The same revocation **with** its own record commits, and
  the fresh scope shows it revoked.
- **A22, the real-server rows** (`audit.md` §10; the rows without a server are in
  `iam-on-audit`), with `RequireAuditedOperation`, `RejectRawSql` and `IamProtocolExemption`
  installed:
  - authorization-code and refresh-token issuance at the token endpoint persisted without
    an audited operation;
  - the pruning hosted service run twice with a warm cache removes the expired rows, one
    command per permit;
  - administrative revocation inside an IAM operation commits with its operation record;
  - **tracked Identity-user save under protocol scope:** inside an `IamProtocolScope`
    opened by the real token endpoint pipeline (for example a test OpenIddict server event
    handler on the token request), a tracked change to a real `IamUser` (through the
    `IamDbContext` of that request, for example a changed `SecurityStamp` or
    `AccessFailedCount`) followed by `SaveChanges` is rejected in `SavingChanges` with
    `AuditOperationRequiredException`, because `IamProtocolExemption.AllowsSave` admits only
    OpenIddict token and authorization entries. Assert that a command spy records no
    `UPDATE` on the users table, and that a fresh-scope re-read shows the user unchanged.
    This complements the early test-entity fixture in `iam-on-audit`, which stays;
  - a management write (`UserManager.UpdateAsync`) outside an audited operation and outside
    protocol scope is rejected before SQL with `AuditOperationRequiredException`: a command
    spy sees nothing and a fresh-scope re-read shows the rows unchanged;
  - the tagged `ExecuteUpdate` row follows the mechanism chosen above: rejected while the
    tag matching stands, admitted once per permit if a decided replacement lands.
- The rate limiter rejects bursts on the token endpoint; a deactivated account or a changed
  security stamp fails refresh.

## Docs

- New `docs/reference/packages/NEvo.Iam.Identity.md`:
  - flows and token contents;
  - persistence on `IamDbContext` (contributors, store registration, rejected
    configurations 1–2, the protocol scope, the revocation and pruning mechanism and why);
  - the outcomes of both [hyp] checks, and the providers the revocation was verified on;
  - **production deployment obligations of the host:** HTTPS, certificate and secret
    provisioning and rotation, database-level audit protection, infrastructure audit,
    reverse-proxy and rate-limit settings.
- `docs/reference/packages/NEvo.Iam.md`: update the SQLite `TagWith` finding with the
  outcome.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
- `dotnet list NEvo.sln package --vulnerable` reports nothing for the new projects.
