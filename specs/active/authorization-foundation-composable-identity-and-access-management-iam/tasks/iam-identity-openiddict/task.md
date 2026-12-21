# NEvo.Iam.Identity: Identity and OpenIddict on the IAM boundary, protocol server and identity host

New project `src/NEvo.Iam.Identity` (DEC-10, DEC-13, DEC-16, DEC-18; R-I5, R-I6, R-S9;
architecture §1a, §7 "Identity", §7a and §7b). It references `NEvo.Iam`,
`NEvo.Web.Authorization`, `OpenIddict.AspNetCore`, `OpenIddict.EntityFrameworkCore` and
`Microsoft.AspNetCore.Identity.EntityFrameworkCore`. Add it to `NEvo.sln` and enable NuGet audit.
Rate limiting, antiforgery and TOTP come from the ASP.NET Core shared framework and Identity, so
no further package is added.

**Ordering:** this Task runs after `legacy-removal-invoice-example`, so no example consumer still
depends on the legacy `Identity.Api` issuer or its role claims when that issuer is replaced here.
Sign-in, self-service and the login UI are in `iam-identity-sign-in`. Administrative account and
client management are in `iam-identity-account-management`.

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
    complete. Run every store operation and protocol flow under the guard; an un-overridden
    bulk command fails the test.
- **Protocol scope (§7b):**
  - `IamOpenIddictTokenStore` and `IamOpenIddictAuthorizationStore` derive from the OpenIddict
    EF stores and override `PruneAsync` and the bulk revocation methods. Each override runs
    NEvo's own `ExecuteUpdate`/`ExecuteDelete` query with the constant tag
    `nevo-iam:protocol:<operation>:<table>`, inside one `IamProtocolOperation` permit;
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
  through `IIamAuditWriter` inside IAM operations. Use an internal client-registration
  operation that `iam-identity-account-management` exposes as commands.
- **Replace** `examples/ExampleApp/NEvo.ExampleApp.Identity.Api` with a host on
  `NEvo.Iam.Identity`:
  - protocol endpoints and keys;
  - no hardcoded roles, no `ShowPII`, no password flow, no ephemeral keys outside
    Development;
  - migrations regenerated with the host's provider.
  The login pages are added in `iam-identity-sign-in`.

## Tests (new project `tests/NEvo.Iam.Identity.Tests`, SQLite file database, fresh-scope checks)

- **AC10:**
  - authorization code + PKCE works, and a request without PKCE is rejected;
  - client credentials works;
  - password and implicit grants are rejected;
  - startup fails outside Development without certificates;
  - token claims are exactly as listed.
- **Identity resolution:** a client-credentials token resolves to `Service(client_id)`
  through `AddHttpIdentity`; an authorization-code token resolves to `User(sub)`.
- **§7b:** T2, T4, T7 rows 1–2, T8, T9 and T30.
- **T17, OpenIddict revocation case** (the unrelated-`OperationId` case is in
  `iam-persistence-boundary`): inside an IAM operation, a real token or authorization
  revocation through the derived store's tagged `ExecuteUpdate` with **no** success audit
  record of the operation's own `OperationId` → `Left(IamAuditMissingException)`. A fresh
  scope with a new `IamDbContext` shows the tokens and authorizations unrevoked (status
  unchanged), and the coordinator issued no `COMMIT`. The same revocation **with** its own
  record commits, and the fresh scope shows it revoked.
- The rate limiter rejects bursts on the token endpoint; a deactivated account or a changed
  security stamp fails refresh.

## Docs

- New `docs/reference/packages/NEvo.Iam.Identity.md`:
  - flows and token contents;
  - persistence on `IamDbContext` (contributors, store registration, rejected
    configurations 1–2, the protocol scope and tagged bulk operations, pruning);
  - the outcomes of both [hyp] checks;
  - **production deployment obligations of the host:** HTTPS, certificate and secret
    provisioning and rotation, database-level audit protection, infrastructure audit,
    reverse-proxy and rate-limit settings.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
- `dotnet list NEvo.sln package --vulnerable` reports nothing for the new projects.
