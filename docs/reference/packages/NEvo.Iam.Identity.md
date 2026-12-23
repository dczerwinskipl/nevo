---
id: packages.nevo-iam-identity
type: reference
title: NEvo.Iam.Identity
status: draft
dependencies:
  - NEvo.Iam
  - NEvo.Web.Authorization
summary: >
  The identity provider of NEvo.Iam: ASP.NET Core Identity and OpenIddict on IamDbContext, authorization code with PKCE,
  client credentials and refresh token, token contents, protocol scope, revocation and pruning, and the production
  obligations of the host.
read_when:
  - hosting the identity provider (AddNevoIamIdentity, MapNevoIamIdentity)
  - working on OpenIddict or Identity persistence, token revocation or pruning
  - deploying an identity host
---

# NEvo.Iam.Identity

## Purpose

`NEvo.Iam.Identity` turns a host into an OAuth 2 token server whose accounts, clients, tokens and audit records live in the
single IAM persistence boundary of [`NEvo.Iam`](NEvo.Iam.md). Access tokens identify a principal; they carry no roles or
permissions, which resource servers resolve themselves.

Not in this package yet: the login pages and self-service (sign-in Task), and the account and client management commands
(management Task). Client registration exists as an internal audited operation only.

## Hosting

```csharp
services.AddMessages();
services.AddCommands();
services.AddQueries();
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions();
services.AddNevoIam(configuration, iam => iam.UseDbContext(options => options.UseSqlServer(
    connectionString, sql => sql.MigrationsAssembly(typeof(Program).Assembly.GetName().Name))));
services.AddNevoAuthorization(a => a.UseNevoIam().AddMessageAuthorization());
services.AddNevoIamIdentity(configuration, identity => identity.AddScope("orders", "orders-api"));
// ...
app.UseAuthentication();
app.MapNevoIamIdentity();
```

The host does **not** call `AddEntityFrameworkStores`, `UseEntityFrameworkCore` or `UseDbContext` for OpenIddict.
Generate migrations in the host and apply them before it starts, as described in [`NEvo.Iam`](NEvo.Iam.md). See
`examples/ExampleApp/NEvo.ExampleApp.Identity.Api`.

`AddNevoIamIdentity` is called once. `IamIdentityBuilder` offers `AddScope(scope, resources)`,
`UseSigningCertificate`, `UseEncryptionCertificate`, `AddRetiringSigningCertificate`, `AddRetiringEncryptionCertificate` and `ConfigureIdentity(IdentityOptions)`. `IamIdentityOptions` is bound
from `Iam:Identity`:

| Setting | Default | Meaning |
|---|---|---|
| `Issuer` | request address | Token issuer |
| `Audience` | `nevo` | `aud` when no granted scope declares a resource |
| `AccessTokenLifetime` / `RefreshTokenLifetime` | 30 min / 7 days | |
| `TokenRequestLimit` / `TokenRequestWindow` | 60 / 1 min | Per remote address, over token, introspection and revocation; must be positive |
| `PruningInterval` / `PruningMinimumAge` | 1 h / 14 days | The interval must be 1 ms to 49 days |
| `TwoFactorChallengeLifetime` | 5 min | Two-factor challenge cookie |
| `SigningCertificate:Path`, `:Password` (and `EncryptionCertificate`) | none | PKCS#12 files |
| `RetiringSigningCertificates:0:Path`, `:Password` (and `RetiringEncryptionCertificates`) | none | Replaced certificates, see [Certificate rotation](#certificate-rotation) |

## Flows and endpoints

Enabled: authorization code with mandatory PKCE (`S256` only; OpenIddict's `plain` is removed), client credentials and
refresh token. Password and implicit flows are rejected, and adding a flow, `plain` or turning PKCE off fails startup.

| Endpoint | Notes |
|---|---|
| `/connect/authorize` | Accepts the application cookie only; the two-factor cookie authenticates nothing. Without it, it challenges (`/Account/Login`), or returns `login_required` for `prompt=none`. There is no consent page: only clients registered with implicit consent are served. `max_age` is not honoured |
| `/connect/token` | Rate limited |
| `/connect/logout` | Signs out only on a POST with a valid antiforgery token; otherwise it shows a confirmation form |
| `/connect/introspect`, `/connect/revoke` | Served by OpenIddict; rate limited |

A deactivated account (`IamUser.IsDeactivated`) or a changed security stamp cannot authorize, exchange a code or refresh.
Already issued access tokens stay valid until they expire. Refresh tokens rotate; replaying a redeemed one revokes its chain.

## Access token contents

Signed, not encrypted, so resource servers validate them with the published keys (`/.well-known/jwks`).

| Claim | User (code, refresh) | Service (client credentials) |
|---|---|---|
| `sub` | user id | client id |
| `principal_kind` | `user` | `service` |
| `name` | user name | absent |
| `client_id`, `scope`, `aud`, `iss`, `exp` | yes (`scope` when scopes were granted) | yes |

No roles, permissions, email or security stamp. OpenIddict adds protocol metadata: `jti`, `iat`, `oi_prst`, `oi_au_id`,
`oi_tkn_id`. `AddHttpIdentity` of `NEvo.Web.Authorization` resolves these tokens to `User(sub)` and `Service(client_id)`.
A client that requests `openid` also gets an ID token; the scope is OpenIddict's default.

## Persistence on `IamDbContext`

- **Model.** An internal `IIamModelContributor` adds `IamUser`, user claims, logins and user tokens (no Identity roles) and
  `ModelBuilder.UseOpenIddict()`, all in schema `iam`, with no navigation into the IAM management entities. OpenIddict
  tokens and authorizations are annotated as protocol state.
- **Stores.** `UserOnlyStore<IamUser, IamDbContext, string>`; the OpenIddict Entity Framework Core stores with
  `UseDbContext<IamDbContext>()`, the application, authorization and token stores being NEvo's derived ones.
- **Rejected configurations** (`IamPersistenceConfigurationException` at startup): (1) another or a second
  `IUserStore<IamUser>`; (2) OpenIddict stores on another context, replaced or registered again (including a second
  `UseEntityFrameworkCore()`), and OpenIddict's Quartz integration. A host's `AddEntityFrameworkStores` called *after*
  `AddNevoIamIdentity` adds nothing (Identity uses `TryAdd`), so it is neither effective nor reported.
- **Transactions.** Management changes are audited operations on store `"nevo-iam"`; Identity and OpenIddict saves join the
  coordinator transaction and commit once, with the audit record.
- **Protocol scope.** A middleware added by a startup filter opens it around the five endpoints (OpenIddict handles
  introspection and revocation inside authentication, where endpoint filters do not reach); the pruning service opens it
  too. Inside it, and outside an operation, only token and authorization entries can be saved. It matches the request path
  exactly: with `app.UsePathBase(...)` it does not open, and token issuance fails closed.
- **Completeness.** A token or authorization change made *inside* an audited operation (administrative revocation) counts as
  a change: the operation needs its own success record.

### Revocation and pruning

Everything is tracked changes saved with `SaveChanges`; **no bulk DML is issued**, so no query tag or command permit is
needed on any provider (owner decision 90bf2fef; SQLite does not render `TagWith` for `ExecuteUpdate`). The protocol
exemption is unchanged: untagged or unauthorized `ExecuteUpdate`/`ExecuteDelete` is still rejected before SQL.

- The derived stores pin OpenIddict's `DisableBulkOperations`, which covers pruning and deletion.
- They override the revocation methods: one tracked load and one `SaveChanges` per call. OpenIddict's own tracked path saves
  once per row, which is quadratic (1000 tokens took 5.5–8 s; now about 0.5 s on SQLite and on SQL Server LocalDB, on one
  development machine). Rows are loaded into memory, so a revocation of very many tokens (a whole client) costs memory
  in proportion.
- **Concurrency.** A row changed concurrently (OpenIddict's concurrency token) is not overwritten. The other rows are
  revoked and the call fails; inside an audited operation the failure rolls all of them back.
- `IamTokenPruningService` replaces the Quartz integration. It removes up to 1000 rows per `SaveChanges`.

### Verified store behaviour (OpenIddict 7.10.1)

- **Store-owned transactions.** The stores begin a transaction around pruning and deletion only when none is active: with the
  coordinator transaction attached, `BeginTransaction` throws before reaching the database, OpenIddict swallows it and the
  statements join. No store override is needed for this.
- **Bulk DML.** The stores issue it only when `DisableBulkOperations` is false (pruning, deletion of applications and
  authorizations, the revocation methods). With the pinned option, the tests run every revocation, deletion, pruning and
  protocol flow and observe none.
- **Providers verified:** SQLite (file database) and SQL Server (LocalDB, `Category=SqlServer`; CI runs them against its SQL
  Server container). No other provider is verified, nor are retrying execution strategies.

## Security audit

Client registration, redirect URI changes and secret rotation write `client.registered`,
`client.redirect-uris-changed` and `client.secret-rotated` through `IAuditLog` inside audited operations. Records never
contain secrets. Token issuance and validation are not audited one by one.

## Production obligations of the host

- **HTTPS** for every endpoint. OpenIddict rejects plain HTTP; a TLS-terminating proxy must forward the original scheme.
- **Certificates.** Outside Development both certificates are required, must be currently valid, and no other key than
  these and the retiring ones may be used. Provision, protect and [rotate](#certificate-rotation) them. Protect the ASP.NET
  Core Data Protection keys (cookies, antiforgery) and share them between instances.
- **Secrets.** Client secrets, certificate passwords and the connection string come from a secret store, and are rotated.
- **Database.** Protect the append-only audit table with database permissions, restrict access to the `iam` schema, back it up.
- **Infrastructure audit** of certificate, configuration and deployment changes; IAM cannot observe them.
- **Reverse proxy and rate limits.** The limiter keys on the remote address: configure forwarded headers
  (`app.UseForwardedHeaders()` before `app.UseAuthentication()`, or `ASPNETCORE_FORWARDEDHEADERS_ENABLED`), or every client
  shares the proxy's bucket. The limiter runs inside authentication. It is per instance; add a limit at the proxy for a
  cluster.

### Certificate rotation

A retiring certificate is published in the key set and validates and decrypts what was issued with it, but issues nothing,
even when it expires later than its replacement.

1. Make the new certificate the signing or encryption certificate and list the old one as retiring, in one deployment.
2. Keep the old one listed until everything issued with it has expired: `RefreshTokenLifetime` for both purposes (refresh
   tokens are signed and encrypted), counted from the last instance that issued with it.
3. Remove it.

With several instances, first deploy the new certificate as retiring everywhere (published, not yet used), then swap the
two, so that no instance meets a key it does not know.

## Dependencies

`NEvo.Iam`, `NEvo.Web.Authorization`, `Microsoft.AspNetCore.Identity.EntityFrameworkCore`, `OpenIddict.AspNetCore`,
`OpenIddict.EntityFrameworkCore`, and `Microsoft.Bcl.Cryptography` (pins OpenIddict's transitive version past
GHSA-jhxf-6qff-p2jg).

## Tests

`tests/NEvo.Iam.Identity.Tests/` runs a test server with the real OpenIddict server: `ProtocolTests` (flows, claims,
keys, rate limit, deactivation), `PersistenceTests` (audited operations, rollback, the protocol scope, rejected
configurations) and `RevocationTests` (both providers).
