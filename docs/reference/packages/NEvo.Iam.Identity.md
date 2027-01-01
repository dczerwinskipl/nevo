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
  client credentials and refresh token, token contents, sign-in, MFA and account self-service, the login pages,
  account and client management, protocol scope, revocation and pruning, and the production obligations of the host.
read_when:
  - hosting the identity provider (AddNevoIamIdentity, MapNevoIamIdentity)
  - managing accounts or OAuth clients, or adding this package to an existing IAM database
  - mapping the login pages (MapNevoIamLogin), writing a login UI (IIamSignInService, IIamAccountSelfService) or working on
    MFA enrollment
  - working on OpenIddict or Identity persistence, token revocation or pruning
  - deploying an identity host
---

# NEvo.Iam.Identity

## Purpose

`NEvo.Iam.Identity` turns a host into an OAuth 2 token server whose accounts, clients, tokens and audit records live in the
single IAM persistence boundary of [`NEvo.Iam`](NEvo.Iam.md). Access tokens identify a principal; they carry no roles or
permissions, which resource servers resolve themselves.

The package has login pages, which take the name, logo and color of the host or a template of its own:
[IAM login pages](../../usage/iam-login-pages.md). Accounts and clients are managed with [commands and queries](#management),
dispatched in process or over HTTP.

## Hosting

```csharp
services.AddMessages();
services.AddCommands();
services.AddQueries();
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions();
services.AddNevoIam(configuration, iam => iam.UseDbContext(options => options.UseSqlServer(
    connectionString, sql => sql.MigrationsAssembly(typeof(Program).Assembly.GetName().Name))));
services.AddNevoAuthorization(a => a
    .UseNevoIam()
    .AddPermissionsFrom(typeof(IamUser).Assembly) // iam.accounts.read, iam.accounts.manage, iam.clients.manage
    .AddMessageAuthorization()
    .AddHttpIdentity());
services.AddNevoIamIdentity(configuration, identity => identity.AddScope("orders", "orders-api"));

// The management API takes access tokens of this server (see "Management").
services.AddOpenIddict().AddValidation(validation => { validation.UseLocalServer(); validation.UseAspNetCore(); });
services.AddAuthorization(o => o.DefaultPolicy =
    new AuthorizationPolicyBuilder(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme).RequireAuthenticatedUser().Build());
// ...
app.UseAuthentication();
app.UseAuthorization(); // explicitly, after UseAuthentication
app.MapNevoIamIdentity(); // protocol endpoints with the sign-out page, and the management API under "/iam"
app.MapNevoIamLogin();    // sign-in, MFA setup and password reset; leave it out for a login UI of your own
```

The host does **not** call `AddEntityFrameworkStores`, `UseEntityFrameworkCore` or `UseDbContext` for OpenIddict.
Generate migrations in the host and apply them before it starts, as described in [`NEvo.Iam`](NEvo.Iam.md). See
`examples/BookingSystem/NEvo.Booking.Identity.Api`.

`AddNevoIamIdentity` is called once, after `AddNevoIam`. Without `AddPermissionsFrom`, the start fails. The reverse fails too:
in a host with `AddNevoIam`, the permissions of this package need `AddNevoIamIdentity`. Registered alone they would not count
as management permissions and could be granted without MFA, so the start fails with `AuthorizationConfigurationException`, which
names them. The defining type decides, never the id.
`IamIdentityBuilder` offers `AddScope(scope, resources)`,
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
| `MfaEnrollmentLifetime` | 5 min | Enrollment cookie and pending enrollment |
| `MfaEnrollmentCodeLifetime` | 1 h | Enrollment code |
| `BootstrapMfaEnrollmentCode` | none | Secret, at least 32 characters, see [MFA](#mfa) |
| `PasswordResetTokenLifetime` | 1 h | |
| `AccountRequestLimit` / `AccountRequestWindow` | 20 / 1 min | Per remote address, over sign-in, password and MFA calls |
| `TrustedRedirectUris` | empty | Where clients may send users, see [Trusted redirect destinations](#trusted-redirect-destinations) |
| `Login:Name`, `:Logo`, `:LogoDark`, `:Color`, `:Template` | the default pages | The look of the login pages, see [Settings](../../usage/iam-login-pages.md#settings) |
| `SigningCertificate:Path`, `:Password` (and `EncryptionCertificate`) | none | PKCS#12 files |
| `RetiringSigningCertificates:0:Path`, `:Password` (and `RetiringEncryptionCertificates`) | none | Replaced certificates, see [Certificate rotation](#certificate-rotation) |

## Flows and endpoints

Enabled: authorization code with mandatory PKCE (`S256` only; OpenIddict's `plain` is removed), client credentials and
refresh token. Password and implicit flows are rejected, and adding a flow, `plain` or turning PKCE off fails startup.

| Endpoint | Notes |
|---|---|
| `/connect/authorize` | Refuses a client with an [untrusted redirect URI](#trusted-redirect-destinations). Accepts the application cookie only; the two-factor cookie authenticates nothing. Without it, it challenges (`/Account/Login`), or returns `login_required` for `prompt=none`. There is no consent page: only clients registered with implicit consent are served. `max_age` is not honoured |
| `/connect/token` | Rate limited |
| `/connect/logout` | Signs out at once with an `id_token_hint` of the signed-in user, without a session, or on a POST with a valid antiforgery token; otherwise it shows the confirmation page |
| `/connect/introspect`, `/connect/revoke` | Served by OpenIddict; rate limited |

A deactivated account (`IamUser.IsDeactivated`) or a changed security stamp cannot authorize, exchange a code or refresh.
Already issued access tokens stay valid until they expire. Refresh tokens rotate; replaying a redeemed one revokes its chain.

## Trusted redirect destinations

Clients are registered with automatic consent: the user is never asked. A client with automatic consent is therefore a
**trusted first-party application**, and the **host** decides where its codes may go. It lists complete redirect and
post-logout redirect URIs in `Iam:Identity:TrustedRedirectUris`:

```json
{
  "Iam": {
    "Identity": {
      "TrustedRedirectUris": [
        "https://app.example.com/signin-oidc",
        "https://app.example.com/signout-callback-oidc",
        "com.example.app:/callback"
      ]
    }
  }
}
```

The list comes from host configuration only and is read at start. No command or endpoint changes it, and
`iam.clients.manage` gives no way around it.

**Matching is exact.** The URI is compared with the entry as written, port and path included. There is no normalization,
wildcard, prefix or approval of an origin: `https://App.example.com/cb`, `https://app.example.com:443/cb` and
`https://app.example.com/cb/` all differ from `https://app.example.com/cb`.

| Environment | List | Result |
|---|---|---|
| Outside Development | empty | No redirect URI is trusted. The host starts, because client credentials need none, and logs a Warning |
| Development | empty | Every well-formed URI, with a Warning |
| Any | not empty | Only listed URIs |

**Entries** are absolute, without a fragment, user information or `*`; an invalid one fails startup and is named. Outside
Development they use `https`, with two exceptions for native applications (RFC 8252) that only a **public** client may
use:

- `http` on the literal `127.0.0.1` or `[::1]` with a fixed port (not `localhost`);
- a private-use scheme in reverse-domain form, for example `com.example.app:/callback`.

**Where it applies.**

- `RegisterClient` (redirect and post-logout URIs) and `ChangeClientRedirectUris` refuse an untrusted URI before writing:
  a validation failure with the audit reason `redirect-not-trusted`.
- `/connect/authorize` and every code and refresh exchange require **all** redirect URIs registered for the client to be
  trusted. This also covers clients registered earlier.
- `/connect/logout` requires the requested post-logout URI to be trusted. Without a `client_id` it must be trusted for
  every client that registered it.

The server never redirects to a refused URI: authorize and end-session answer 400 themselves, and the token endpoint
returns `invalid_grant`. A refusal logs a Warning with the client id and writes no audit record. Client credentials are
not affected.

**Moving a client to a new URI:** add the new URI to the list and restart; run `ChangeClientRedirectUris`; then remove
the old URI from the list and restart. No command changes **post-logout** URIs: delete the client and register it again.
Removing a URI does not end access tokens already issued; they expire.

Not supported: a consent page, third-party applications and variable loopback ports.

## Sign-in and self-service

`MapNevoIamLogin` maps pages over the two services below. A login UI of the host **must** use `IIamSignInService` and `IIamAccountSelfService`. Raw `SignInManager`/`UserManager` writes are
rejected outside an audited operation, and `SignInManager` sign-in calls skip the audit, the lockout commit and the MFA
rule. Both services need an HTTP request.

Each call is one audited operation in its **own** transaction on `"nevo-iam"` (`RequiresNew`): it commits even when the
caller's transaction rolls back. State and audit commit together, and cookies are written only after the commit is
confirmed. Any transaction failure (audit insert, commit, uncertain commit, cancellation) is a `Left` with **no cookie**.

| Call | Notes |
|---|---|
| `PasswordSignInAsync(userName, password, persistent)` | By user name. A wrong password commits the failure count and the lockout; a right one resets the count only when the result is `Succeeded` |
| `TwoFactorSignInAsync(code, persistent)` | TOTP or recovery code, for the account of the two-factor challenge. The session carries `amr=mfa`. "Remember this browser" is not offered |
| `SignOutAsync` | Removes the application, challenge and enrollment cookies |
| `ChangePasswordAsync(current, new)` | Signed-in account. A wrong current password counts towards the lockout; a change resets the count only without MFA (see [lockout](#account-protections-and-audit)). The session is refreshed, or ended (see [MFA](#mfa)) |
| `RequestPasswordResetAsync(userNameOrEmail)` | Same result for an unknown account |
| `ResetPasswordAsync(userId, token, new)` | The token is time limited and works once |
| `BeginMfaEnrollmentAsync(authorizationCode)` / `CompleteMfaEnrollmentAsync(code)` | See [MFA](#mfa). Recovery codes are returned once |
| `RemoveMfaAsync(code)` | Signed-in account, with a TOTP or recovery code. Signs a privileged account out |

A refused self-service call is `Left(IamAccountOperationException)` with stable codes (`NotSignedIn`, `PasswordMismatch`,
`InvalidToken`, `InvalidCode`, `EnrollmentNotAuthorized`, `EnrollmentExpired`, `MfaAlreadyEnrolled`, Identity's password
policy codes, and others). Too many requests are `Left(IamRateLimitExceededException)`.

**Password reset delivery.** Register Identity's `IEmailSender<IamUser>`; `SendPasswordResetCodeAsync` receives the token.
Without one, an error is logged and nothing is sent. The sender runs inside the request: **queue** the message there, or the
response time tells which accounts exist.

### UI contract

| `IamSignInResult` | Host UI |
|---|---|
| `Succeeded` | Redirect to the return URL (a local one only) |
| `RequiresTwoFactor` | Show the second-factor page and post the code to `TwoFactorSignInAsync` |
| `MfaEnrollmentRequired` | Show the MFA enrollment page |
| `Failed`, `LockedOut`, `NotAllowed`, or any `Left` | One generic "sign-in failed" response |

On the second-factor page, a failure stays on that page while the challenge is valid and otherwise returns to the password
page. Protect every POST with antiforgery; the services do not do it for the host.
`src/NEvo.Iam.Identity/Login/LoginEndpoints.cs` implements this table for the pages of the package.

### MFA

Outside Development, an account whose effective access ([`NEvo.Iam`](NEvo.Iam.md)) contains any IAM management permission
must use a second factor. An application permission does not count, whatever its id. `NEvo.Iam` itself withholds
management permissions from every identity without MFA ([Management access needs MFA](NEvo.Iam.md#management-access-needs-mfa));
this package adds what it does with sessions and tokens. Such an account:

- gets no session or token without it. The authorize endpoint challenges again, and a refresh fails with `invalid_grant`,
  for a session or token obtained before the account became privileged;
- is never given a new application cookie by self-service unless the session used a second factor: removing MFA, or changing
  the password in a session older than the grant, **signs it out**. Such a session cannot enroll either; signing in again
  ends it and returns `MfaEnrollmentRequired`;
- without a second factor gets `MfaEnrollmentRequired` and only the **enrollment cookie** (scheme
  `Nevo.Iam.MfaEnrollment`, `HttpOnly`, `Secure`, `SameSite=Strict`). It is not a session: no endpoint, token or other
  account call accepts it. It works until the enrollment completes, expires, or the security stamp changes;
- needs an **authorization code** to start enrollment, so that a password alone never enrolls an authenticator, also after
  a reset or removal.

The code comes from one of three sources:

- The management command `IssueMfaEnrollmentCode` (`POST /accounts/mfa-enrollment-code`), for an administrator: see
  [Recovering a lost second factor](#recovering-a-lost-second-factor).
- `IIamMfaEnrollmentAuthorization.CreateCodeAsync(userId)`: audited, and **it performs no authorization check**. Call it
  only from trusted host code, and give the code to the owner separately from the password.
- `Iam:Identity:BootstrapMfaEnrollmentCode`: for the first administrator, when nobody can issue a code yet. It works only
  for the account of `Iam:Bootstrap:AdministratorSubject` and only until that account has completed one enrollment. Take it
  from a secret store and remove it afterwards.

An issued or host-created code:

- is 32 random bytes (Base64Url). Only its SHA-256 hash is stored, one per account: a new code replaces the previous one;
- works once, for that account only, only with the enrollment cookie (so after the correct password), for
  `MfaEnrollmentCodeLifetime`, and until the security stamp changes (a password change or reset, an MFA change);
- when an administrator issued it, is checked again when used: the issuer is still usable (an active account or a registered
  client), still holds `iam.accounts.manage` and covers every grant of the account. A permission the host does not register
  fails closed. A code of `CreateCodeAsync` has no issuer and skips this check.

A wrong, expired, used, replaced or no longer covered code gives the same `EnrollmentNotAuthorized` and counts towards the
lockout.

#### Recovering a lost second factor

The order matters: each of the first two steps changes the security stamp, which ends earlier reset tokens and codes.

1. Verify the person, then run `ResetAccountMfa`.
2. When the password is lost or may be known to others, run `ResetAccountPassword`, and let **the user set the new
   password** with the link from the e-mail.
3. Only then run `IssueMfaEnrollmentCode`, and hand the code to the user over a channel separate from the password and from
   the e-mail of step 2.
4. The user signs in with the password, gets `MfaEnrollmentRequired`, enters the code, enrolls, and signs in again with the
   second factor.

`ResetAccountMfa` after `ResetAccountPassword`, but before the user used the link, makes that link invalid: run
`ResetAccountPassword` again. `ResetAccountMfa` neither clears the failure count nor ends a lockout, and a locked account
cannot enroll until the lockout ends; `ResetAccountPassword` does both, because the old password stops working.

Issuing is refused for an unknown or deactivated account, one with MFA still enabled, one without a password, one that holds
more than the actor, and the actor's own account. It is also refused for a `system` identity: the issuer is checked again when
the code is used, which only an account or a client can pass. Trusted host code uses
`IIamMfaEnrollmentAuthorization.CreateCodeAsync` instead. Nothing sends the code: it is in the one response of the call.

Enrollment enables the second factor only after a code of the new authenticator verifies. After an enrollment with the
enrollment cookie, the user signs in again. Accounts without management permissions enroll from a signed-in session, with no
authorization code.

**Existing sessions.** A session obtained with the password alone has no management access from the first request after
the grant. It ends at Identity's next security-stamp validation
(`SecurityStampValidatorOptions.ValidationInterval`, 30 minutes by default): the session is rejected and its cookie
removed, and the next sign-in returns `MfaEnrollmentRequired` or `RequiresTwoFactor`. Until then it still works for
everything except management access. There is no read per request. When the access cannot be read, the request fails. The
package replaces `ISecurityStampValidator` for this; a host that replaces it again loses the session end, not the denial
of management access.

### Account protections and audit

- Password policy (Identity's, with a minimum length of 12) and lockout; change them with `ConfigureIdentity`. Startup
  fails when the minimum length is below 8, lockout is off for new users, more than 20 attempts are allowed or the lockout
  is shorter than a minute.
- The account rate limit is per instance and per remote address (see forwarded headers below). A limited request is not
  evaluated and not audited.
- The login pages send `Content-Security-Policy: frame-ancestors 'self'`, so no other site can frame them, and
  `Referrer-Policy: strict-origin`, so the token of a reset link stays out of the `Referer` header.
- Cookies are `HttpOnly` and `Secure`; the application cookie is `SameSite=Lax`, the challenge and enrollment cookies `Strict`.
- **Lockout.** The failure count is reset only when the whole sign-in succeeds: the password alone resets nothing when a
  second factor or an enrollment follows, so entering it again does not give new guesses of a second-factor or enrollment
  code. A completed enrollment, `ResetAccountPassword` and a successful `RemoveMfaAsync` also clear the count. A successful
  `ChangePasswordAsync` clears it only for an account **without** MFA, where the password is the whole proof; with MFA it does
  not, so password changes give no new guesses of a code for `RemoveMfaAsync`.
- **A code is accepted once** (RFC 6238 §5.2). After a TOTP code is accepted, by a sign-in, an enrollment or
  `RemoveMfaAsync`, only a code of a later 30-second step is accepted, at every instance that uses the database. So the code
  that completed the enrollment does not sign in: the user enters the next one. A repeated code gets the answer of a wrong one
  but does not count towards the lockout (audit reason `code-already-used` instead of `invalid-code`). Of two requests at once
  one succeeds, and a code of an operation that did not commit can be entered again. The last accepted step is in Identity's
  user token table (`AspNetUserTokens`), so there is no migration; a new authenticator key starts without one. The enrollment
  issues keys for six-digit HMAC-SHA-1 codes, and only those are accepted: a host's own `AuthenticatorTokenProvider` with other
  codes does not work.

Audit actions, with the account as target and no passwords, tokens, keys or codes: `authentication.succeeded`, `.failed`,
`.rejected`, `.mfa-required`, `.mfa-enrollment-required`, `.recovery-code-used`, `.signed-out`, `account.locked-out`,
`password.changed`, `.change-failed`, `.reset-requested`, `.reset`, `.reset-failed`, `mfa.enrollment-authorized`,
`.enrollment-started`, `.enrolled`, `.enrollment-failed`, `.removed`, `.removal-failed`. `mfa.enrollment-authorized`
records the expiry; `mfa.enrollment-started` the kind of authorization (`issued` or `bootstrap`, when one was needed) and the
issuer. No record or log contains a code or its hash.

## Management

Every command and query requires its permission, unscoped, and runs through NEvo messaging. Each command is one audited
operation in a transaction on `"nevo-iam"`. There are no default credentials and no call takes or returns a password.

| Permission | Allows |
|---|---|
| `iam.accounts.read` (`ReadAccounts`) | `ListAccounts`, `GetAccount` |
| `iam.accounts.manage` (`ManageAccounts`) | The account commands. It does not include reading |
| `iam.clients.manage` (`ManageClients`) | `ListClients` and the client commands |

`iam.clients.manage` manages clients that are registered with automatic consent, but only for the
[redirect destinations the host trusts](#trusted-redirect-destinations): it cannot send codes elsewhere.

| Message | HTTP, under the prefix (`/iam`) | Effect | Audit action |
|---|---|---|---|
| `CreateAccount(AccountId, UserName, Email)` | `POST /accounts` | Account without a password, then a reset token by email. The caller chooses the id (the tokens' `sub`) | `account.created` |
| `DeactivateAccount(AccountId)` | `POST /accounts/deactivate` | No sign-in, authorization or refresh; revokes sessions and tokens | `account.deactivated` |
| `ReactivateAccount(AccountId)` | `POST /accounts/reactivate` | Revoked tokens stay revoked | `account.reactivated` |
| `DeleteAccount(AccountId)` | `POST /accounts/delete` | Removes the account, its role assignments and direct grants; revokes tokens | `account.deleted`, `iam.role.assignment-revoked`, `iam.permission.revoked` |
| `ResetAccountPassword(AccountId)` | `POST /accounts/reset-password` | The old password stops working, a lockout ends, sessions and tokens are revoked, a reset token is sent | `account.password-reset-initiated` |
| `ResetAccountMfa(AccountId)` | `POST /accounts/reset-mfa` | Removes the authenticator and recovery codes; revokes sessions and tokens | `account.mfa-reset` |
| `IssueMfaEnrollmentCode(AccountId, Code)` | `POST /accounts/mfa-enrollment-code` (`accountId` only) | One code for one MFA enrollment, see [Recovering a lost second factor](#recovering-a-lost-second-factor) | `mfa.enrollment-authorized` |
| `RevokeAccountSessions(AccountId)` | `POST /accounts/revoke-sessions` | New security stamp; revokes authorizations and tokens | `account.sessions-revoked` |
| `GetOwnProfile` (internal) | `GET /me` | Signed-in user's own account and effective permissions (`userName`, `email`, `mfaEnabled`, `permissions`). Needs authentication, no extra permission; 404 for an application or missing account, 403 on refusal, 500 on unexpected failure | none |
| `ListAccounts(Skip, Take)` | `GET /accounts?skip=&take=` | `AccountDto(AccountId, UserName, Email, IsDeactivated, IsLockedOut, MfaEnabled)`, at most 500 | none |
| `GetAccount(AccountId)` | `GET /accounts/details?accountId=` | `AccountDto` | none |
| `RegisterClient(ClientId, DisplayName, Secret, GrantTypes, RedirectUris, PostLogoutRedirectUris, Scopes)` | `POST /clients` (`confidential` instead of `secret`) | Client with implicit consent; confidential with a secret, public without | `client.registered` |
| `ChangeClientRedirectUris(ClientId, RedirectUris)` | `POST /clients/redirect-uris` | The old URIs are rejected at once | `client.redirect-uris-changed` |
| `RotateClientSecret(ClientId, Secret)` | `POST /clients/rotate-secret` (`clientId` only) | The old secret stops working | `client.secret-rotated` |
| `DeleteClient(ClientId)` | `POST /clients/delete` | Removes the client with its authorizations and tokens | `client.deleted` |
| `ListClients(Skip, Take)` | `GET /clients?skip=&take=` | `ClientDto` (no secrets), at most 500 | none |

- **Redirect URIs** (also post-logout) are absolute, without a fragment. Custom schemes of native applications are allowed;
  `javascript:`, `data:` and `vbscript:` are not. Each must also be [trusted by the host](#trusted-redirect-destinations).
- **Breaking change (`GET {prefix}/me`).** `MapNevoIamIdentity(prefix)` now maps `GET {prefix}/me` for the signed-in user's profile and effective permissions. A host that mapped `{prefix}/me` itself (such as a custom `OwnProfile` endpoint) starts, and every `GET {prefix}/me` request then fails as ambiguous (`AmbiguousMatchException`) until the custom mapping is removed.
- **HTTP.** Every endpoint requires an authenticated request by the host's **default authorization policy**: configure it
  as above (or another one), or the requests fail. Statuses follow `NEvo.Messaging.Web`: 401, 403, 404 for an unknown
  account or client, 409 for a concurrency conflict (including `IamConcurrencyConflictException`), and 500 for every
  other failure, including validation and the last-administrator rule. The 409 has the members of
  [every NEvo conflict](NEvo.Messaging.Web.md#concurrency-conflicts). A conflict was 500 before: a client or resilience
  handler that repeats every 5xx no longer repeats it.
- **Client secrets.** The HTTP API generates the secret and returns it once, as `{ clientId, clientSecret }` with
  `Cache-Control: no-store`. An in-process caller generates its own (at least 32 characters). It is stored hashed, and is in no
  audit record, log or message text (`ToString`). If the command fails, no secret is returned; if a commit is uncertain,
  rotate again.
- **Enrollment codes.** The HTTP API generates the code and returns it once, as `{ accountId, code, expiresInSeconds }`
  with `Cache-Control: no-store`, only after the commit. An in-process caller generates its own (32 random bytes,
  Base64Url; any other form is refused). It is in no audit record, log or message text (`ToString`).
- **Reset tokens.** `CreateAccount` and `ResetAccountPassword` need a registered `IEmailSender<IamUser>` and are refused
  without one. The token goes to `SendPasswordResetCodeAsync` only after the command committed; a failing sender is logged and
  does not fail the command. The user completes it with `ResetPasswordAsync`, within `PasswordResetTokenLifetime`, or
  requests a new one.
- **After an MFA reset** a privileged account gets `MfaEnrollmentRequired` and needs an enrollment code: follow
  [Recovering a lost second factor](#recovering-a-lost-second-factor).
- **Anti-escalation.** The actor must hold every effective grant of the account, or of the client as `service:<clientId>`,
  computed by `NEvo.Iam` as enforcement computes it; holding `iam.accounts.manage` or `iam.clients.manage` is not enough.
  It also applies to creating an account or registering a client whose id already has grants.
- **Permissions of other hosts.** The check fails closed: an account or client that holds, directly or through a role, a
  permission this host does not register cannot be managed here by anyone, and the command is denied. On a database shared
  with other hosts, the identity host must therefore register the permissions its accounts and service clients hold.
  Otherwise revoke that grant or assignment first (`RevokeGrant`, `RevokeAssignment`).
- **Last administrator.** The last usable holder of `iam-administrator` (an account that is not deactivated, or a registered
  client) cannot be deactivated or deleted. Concurrent attempts conflict on the role's revision. `RevokeAssignment` of
  `NEvo.Iam` is not covered by this rule.
- **Audit.** A successful command records the actions above, with the actor, the target (`user:<id>` or the client id), the
  operation and its `OperationId`. A denied or failed command, or query, leaves one record. Successful reads record nothing.
- Access tokens already issued stay valid until they expire, also after revocation, deactivation or deletion.

### Adding the package to an existing IAM database

1. Add a migration for the Identity and OpenIddict tables and apply it.
2. Register the permissions (`AddPermissionsFrom`) and call `AddNevoIamIdentity`.
3. The existing `iam-administrator` role does **not** get the three permissions by itself: the start logs a Warning with the
   new version of the role, and an administrator cannot apply the proposal. Approve that exact version in
   `Iam:SystemRoleUpgrade`, as described in [Upgrading the system role](NEvo.Iam.md#upgrading-the-system-role). Until then the
   account and client operations are denied.

## Access token contents

Signed, not encrypted, so resource servers validate them with the published keys (`/.well-known/jwks`).

| Claim | User (code, refresh) | Service (client credentials) |
|---|---|---|
| `sub` | user id | client id |
| `principal_kind` | `user` | `service` |
| `name` | user name | absent |
| `amr` | `mfa` when the session used a second factor, otherwise absent; kept through refresh | absent |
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

Account self-service actions are listed in [Account protections and audit](#account-protections-and-audit), management
actions in [Management](#management). Records are written through `IAuditLog` inside audited operations and never contain
passwords, tokens or secrets. Token issuance and validation are not audited one by one.

## Production obligations of the host

- **HTTPS** for every endpoint. OpenIddict rejects plain HTTP; a TLS-terminating proxy must forward the original scheme.
- **Certificates.** Outside Development both certificates are required, must be currently valid, and no other key than
  these and the retiring ones may be used. Provision, protect and [rotate](#certificate-rotation) them. Protect the ASP.NET
  Core Data Protection keys (cookies, antiforgery) and share them between instances.
- **Redirect destinations.** List every client's redirect and post-logout URI in
  [`TrustedRedirectUris`](#trusted-redirect-destinations); with an empty list only client credentials work.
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
keys, rate limit, deactivation), `SignInTests` and `AccountSelfServiceTests` (sign-in commit contract, login pages, MFA
and self-service), `LoginAppearanceTests` (brand settings and templates), `MfaRecoveryTests` (lockout across sign-in steps, enrollment codes and recovery), `MfaEnforcementTests` (password-only sessions and tokens get no management access), `RedirectTrustTests` (trusted
redirect destinations), `ManagementTests`, `ManagementUpgradeTests` and `OwnProfileTests` (account and client management, the system role upgrade, and `GET {prefix}/me`),
`PermissionRegistrationTests` (the permissions need `AddNevoIamIdentity`), `PersistenceTests` (audited operations, rollback, the protocol scope, rejected
configurations) and `RevocationTests` (both providers). `ExampleHostTests` in `tests/NEvo.Booking.Tests/` signs in at the
example host (`Category=SqlServer`).
