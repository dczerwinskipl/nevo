# NEvo.Iam: management access needs MFA at once

Closes a gap in finished code (DEC-31, architecture §7f "Management access needs MFA at once";
notes 06533f63 and ce300595). Today a session or token obtained with the password alone gains
IAM management access as soon as its account receives a management permission. This is the first
Task of the identity hardening; `identity-mfa-recovery` and `identity-redirect-trust` follow it.

## Owner constraints (binding)

- A password-only session or token never gains management access because its account receives new
  permissions. This holds from the first request after the grant, without a time window.
- The guarantee does not depend on host policies. It is always on and has no option. The only
  exception is Development.

## Scope

**Enforcement, `src/NEvo.Iam`:**
- **`IamMfaRule`** (internal): the claim check and the Development exception, in one place.
  `IamMfaRequirement` of `NEvo.Iam.Identity` takes both from it and drops its own copy.
  - The claim is `amr` = `mfa`, also under the name
    `http://schemas.microsoft.com/claims/authnmethodsreferences`. `acr` is not read.
  - **Merged authentication schemes (note ce300595):** `ActorClaims` can hold several identities. The
    proof counts only when there is at least one authenticated `ClaimsIdentity` and **every
    authenticated one** carries the claim. `ClaimsPrincipal.HasClaim` is not enough: it would accept
    user B's MFA for user A. An additional unauthenticated identity does not matter.
  - Development is `IHostEnvironment.IsDevelopment()`. Without a registered environment the host
    counts as production.
- **`IamAccessProvider`** withholds every IAM management permission
  (`IamDefinitions.IsManagementPermission`) according to the identity table of §7f, which is
  binding. The filter is a separate last step, `IamEffectiveAccess.WithoutManagement`. Business
  permissions are not affected, and no database read is added.
- **Stored access stays unfiltered** in `GetSubjectAccess`, the question "is this account
  privileged", the target side of `PrincipalGuard` and the evaluation of changes.
- **Registration:** the constructor of `IamAccessProvider` becomes internal, so `UseNevoIam()`
  registers it with a factory (`UseAccessProvider<IamAccessProvider>()` needs a public constructor).
  Change `CatalogAndProviderTests`, which calls that directly.
- **Startup check:** `AuthorizationConfigurationException` when an IAM management permission is
  registered and the active `IAccessProvider` is not the one `UseNevoIam()` registered.
- **Result:** the ordinary `PermissionDeniedException` (403) with one denial audit record, and an
  Information log that says management access was withheld because the identity has no MFA.

**Tokens and sessions, `src/NEvo.Iam.Identity`:**
- The access token carries `amr`, copied from the session at the authorize endpoint and kept through
  code and refresh exchange. All three still refuse a token at once when the account needs MFA and
  the session or grant has none.
- One derived `SecurityStampValidator<IamUser>` also applies the MFA rule, at Identity's existing
  `ValidationInterval`: an account that now needs MFA and a session without it → the session is
  rejected and its cookie removed. When the access cannot be read, the request fails.

## Tests

`tests/NEvo.Iam.Identity.Tests`, except H17 and H18, which are in `tests/NEvo.Iam.Tests`. The
expected results in architecture §7f are binding.

| # | Test |
|---|---|
| H3 | A password-only session whose account becomes privileged ends at the periodic validation (fake time). Sessions with MFA, of unprivileged accounts, and in Development stay |
| H15 | The same session is denied a management command **and** a query from the first request after the grant; after sign-in with MFA both work |
| H16 | A password-only access token issued before the grant, at a bearer API with embedded `NEvo.Iam` and without `NEvo.Iam.Identity`: denied. Authorize, code exchange and refresh: refused at once. A token from an MFA session carries `amr` and works, also after a refresh and with the default claim mapping of the JWT handler |
| H17 | Every row of the identity table, for a command and a query. Business permissions stay, `GetSubjectAccess` still shows the management permissions. **Merged principals:** A without MFA and B with MFA, in both orders → withheld; both with MFA → granted; A with MFA plus an unauthenticated identity → granted |
| H18 | A management permission with local roles or a custom provider → startup fails. No `IHostEnvironment` → the host counts as production |

- Existing tests that act as a user without claims get an identity with `amr=mfa` through their
  shared helpers. Do not weaken an assertion to make a test pass.

## Docs

- `docs/reference/packages/NEvo.Iam.md`: management access needs `amr=mfa`; the identity table in
  short; what an external identity provider must send or the host must map; that service clients are
  not affected; that `UseNevoIam()` is the only registration.
- `docs/reference/packages/NEvo.Iam.Identity.md`: `amr` in the access token and the session rule.
  Remove the limitation "a password-only session outlives a new grant".
- `docs/usage/authorization.md` (IAM section): the same rule for the reader who builds a host.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
