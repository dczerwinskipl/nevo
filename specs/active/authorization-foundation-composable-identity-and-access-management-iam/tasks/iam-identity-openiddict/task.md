# NEvo.Iam.Identity: ASP.NET Core Identity and OpenIddict server

New project `src/NEvo.Iam.Identity` (DEC-10, DEC-13; R-I5, R-S9; architecture §1a and §7
"Identity"), referencing `NEvo.Iam`, `NEvo.Web.Authorization`, `OpenIddict.AspNetCore`,
`OpenIddict.EntityFrameworkCore` and `Microsoft.AspNetCore.Identity.EntityFrameworkCore`. Add it
to `NEvo.sln`; NuGet audit enabled.

## Scope

- Dependencies (DEC-13): move every `OpenIddict.*` entry in `Directory.Packages.props` to the latest
  stable major that supports `net10.0` (confirm the version at implementation; 5.6.0 is not kept)
  and `Microsoft.AspNetCore.Identity.EntityFrameworkCore` to the latest `10.0.x`. Migrate the
  OpenIddict API usage.
- `AddNevoIamIdentity(configuration, configure)` and `MapNevoIamIdentity()`:
  - flows: authorization code with mandatory PKCE, client credentials, refresh token; password and
    implicit flows not enabled;
  - keys: configured signing and encryption certificates required outside Development (startup
    fails otherwise); development certificates in Development;
  - access tokens carry `sub`, `principal_kind` (`user` / `service`), `name` (users only),
    `client_id`, `scope`, `aud`, `iss`, `exp` and no roles or permissions; client credentials:
    `sub = client_id`, `principal_kind = service`.
  - Identity user model is not the domain role model (`IdentityRole` is not used for authorization).
- Replace `examples/ExampleApp/NEvo.ExampleApp.Identity.Api` with a host on `NEvo.Iam.Identity`
  (it would break with the version bump otherwise): minimal login UI, no hardcoded roles, no
  `ShowPII`, no password flow, no ephemeral keys outside Development. Regenerate its migrations
  with the host's provider.

## Tests (new project `tests/NEvo.Iam.Identity.Tests`, test host)

- AC10: authorization code + PKCE works and requires PKCE; client credentials works; password and
  implicit grants rejected; startup fails outside Development without certificates; token claims
  exactly as listed, no permission graph.
- A client-credentials token resolves to `Service(client_id)` through `AddHttpIdentity`; an
  authorization-code token resolves to `User(sub)`.

## Docs

- New `docs/reference/packages/NEvo.Iam.Identity.md`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
- `dotnet list NEvo.sln package --vulnerable` reports nothing for the new projects.
