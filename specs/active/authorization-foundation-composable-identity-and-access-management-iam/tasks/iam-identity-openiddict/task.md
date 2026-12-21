# NEvo.Iam.Identity: accounts, OpenIddict server, account protections and authentication audit

New project `src/NEvo.Iam.Identity` (DEC-10, DEC-13, DEC-16; R-I5, R-I6, R-I7, R-S8, R-S9;
architecture §1a, §7 "Identity" and §7a). It references `NEvo.Iam`,
`NEvo.Web.Authorization`, `OpenIddict.AspNetCore`, `OpenIddict.EntityFrameworkCore` and
`Microsoft.AspNetCore.Identity.EntityFrameworkCore`. Add it to `NEvo.sln` and enable NuGet audit.
Rate limiting, antiforgery and TOTP come from the ASP.NET Core shared framework and Identity, so
no further package is added.

**Ordering:** this Task runs after `legacy-removal-invoice-example`, so no
example consumer still depends on the legacy `Identity.Api` issuer or its role claims when that
issuer is replaced here.

## Scope

- **Dependencies (DEC-13):**
  - move every `OpenIddict.*` entry in `Directory.Packages.props` to the latest stable
    major that supports `net10.0` (confirm the version at implementation; 5.6.0 is not
    kept);
  - move `Microsoft.AspNetCore.Identity.EntityFrameworkCore` to the latest `10.0.x`;
  - migrate the OpenIddict API usage.
- `AddNevoIamIdentity(configuration, configure)` and `MapNevoIamIdentity()`:
  - **Flows:** authorization code with mandatory PKCE, client credentials and refresh
    token. Password and implicit flows are not enabled.
  - **Keys:** configured signing and encryption certificates are required outside
    Development, otherwise startup fails. Development uses development certificates.
  - **Access tokens** carry `sub`, `principal_kind` (`user` / `service`), `name` (users
    only), `client_id`, `scope`, `aud`, `iss` and `exp`, and no roles or permissions. For
    client credentials: `sub = client_id` and `principal_kind = service`.
  - `IdentityRole` is not used for authorization.
- **Account protections (DEC-16, architecture §7a), as secure defaults validated at
  startup:**
  - ASP.NET Core Identity password hashing and an enforced password policy;
  - failed-login lockout;
  - rate limiting (ASP.NET Core rate limiter) on login, password-reset and token
    endpoints;
  - password reset with single-use, time-limited tokens and responses that do not reveal
    whether an account exists (enumeration protection);
  - deactivated accounts cannot sign in or obtain or refresh tokens;
  - security-stamp validation, so revocation and password changes end existing sessions
    and refresh tokens;
  - antiforgery protection and secure cookie settings (`Secure`, `HttpOnly`, `SameSite`)
    on the interactive flows;
  - **MFA for privileged human accounts.** Outside Development, an account holding any
    `iam.*` grant (resolved through `IamAccessProvider`) must have TOTP enrolled and pass
    it before a session or token is issued. Without MFA, sign-in is refused with an
    audited outcome. Self-service TOTP enrollment, removal and recovery codes come from
    ASP.NET Core Identity.
- **Authentication audit (DEC-16):** written through the NEvo.Iam audit writers.
  - Record:
    - successful and failed sign-ins;
    - lockouts;
    - password changes and resets;
    - MFA enrollment, removal and recovery-code use;
    - refused privileged sign-ins without MFA.
  - Failures use the failure writer.
  - Never record passwords, tokens, recovery codes or secrets.
  - Successful token validations are not recorded individually.
- **Replace** `examples/ExampleApp/NEvo.ExampleApp.Identity.Api` with a host on
  `NEvo.Iam.Identity`. The version bump would break it otherwise.
  - Minimal login UI with antiforgery, TOTP and reset pages.
  - No hardcoded roles, no `ShowPII`, no password flow, no ephemeral keys outside
    Development.
  - Regenerate its migrations with the host's provider.

## Tests (new project `tests/NEvo.Iam.Identity.Tests`, test host)

- **AC10:**
  - authorization code + PKCE works, and a request without PKCE is rejected;
  - client credentials works;
  - password and implicit grants are rejected;
  - startup fails outside Development without certificates;
  - token claims are exactly as listed, with no permission graph.
- Identity resolution: a client-credentials token resolves to `Service(client_id)` through
  `AddHttpIdentity`, and an authorization-code token resolves to `User(sub)`.
- **Protections:**
  - repeated failed logins lock the account and the lockout is audited;
  - the rate limiter rejects bursts;
  - a reset for an unknown account gets the same response as for a known one;
  - a used or expired reset token fails;
  - a deactivated account cannot sign in or refresh;
  - after a security-stamp change, the refresh token fails;
  - a POST without an antiforgery token is rejected;
  - cookie flags are set.
- **MFA:** in a Production-environment test host, a privileged account without TOTP is
  refused (and audited), and with TOTP it succeeds. A non-privileged account needs no MFA.
- **Audit:** each listed event produces a record with actor, subject, operation, outcome,
  timestamp and correlation, and no credential material. A failed sign-in record survives
  without any business transaction.

## Docs

- New `docs/reference/packages/NEvo.Iam.Identity.md`:
  - flows, token contents, protections and their configuration;
  - MFA rule and audit coverage;
  - **production deployment obligations of the host**: HTTPS, certificate and secret
    provisioning and rotation, database-level audit protection, infrastructure audit, and
    reverse-proxy and rate-limit settings.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
- `dotnet list NEvo.sln package --vulnerable` reports nothing for the new projects.
