# NEvo.Iam.Identity: account, session and OAuth client management

Administrative operations of `src/NEvo.Iam.Identity` (DEC-16; R-I6, R-I7, R-S8; architecture §7a
"Management surface"). They are authorized with NEvo authorization and audited.

## Scope

- Permissions contributed by `NEvo.Iam.Identity`, all unscoped: `iam.accounts.read`,
  `iam.accounts.manage` and `iam.clients.manage`. They are added to the `iam-administrator`
  system template through the hook of `iam-store-catalog-and-provider`. On an existing database
  this follows the G2 proposal rule; nothing is granted silently.
- CQRS commands and queries, each with `[RequirePermission<…>]`. Finalize the shapes here and
  record them in the package doc; wire DTOs use string ids only.
  - **Account lifecycle:**
    - create an account (no default credentials; the account sets its password through a
      reset link);
    - deactivate, reactivate and delete an account;
    - list and get accounts (no credential data).
  - **Credentials:**
    - administrative password reset (issues a reset token flow, never a plaintext
      password);
    - MFA reset (removes the authenticator and recovery codes, and forces re-enrollment).
  - **Revocation:** revoke an account's sessions and refresh tokens (security stamp plus
    OpenIddict token and authorization revocation).
  - **OAuth clients:**
    - register a client;
    - change its redirect URIs;
    - rotate its client secret (the new secret is returned once and never stored in clear
      or audited);
    - delete a client;
    - list clients (no secrets).
- The anti-escalation rule of `iam-management-and-bootstrap` applies:
  - an actor cannot manage an account that holds grants beyond the actor's own grants
    (for example, a non-administrator cannot deactivate or reset an administrator);
  - an actor cannot deactivate or delete the last holder of `iam-administrator`.
- **Audit (DEC-16):**
  - every successful operation is audited in the same transaction;
  - every denied or failed attempt is audited through the failure writer;
  - no secrets, tokens or recovery codes are recorded.
- **Endpoints:** `MapNevoIamIdentity()` exposes these operations under the IAM prefix. Status
  mapping follows the Messaging.Web convention (403/404/500) without a new package reference.

## Tests (`tests/NEvo.Iam.Identity.Tests`)

- Each operation:
  - unauthenticated → 401;
  - missing permission → 403, with the denial audited;
  - granted → success, with an audit record holding actor, subject or resource,
    operation, outcome, timestamp and correlation.
- Deactivation blocks sign-in and refresh. Revocation invalidates existing refresh tokens
  and sessions. MFA reset forces re-enrollment for a privileged account.
- Secret rotation: the old secret stops working, the new one works, and the secret appears
  in no audit record or log.
- Redirect URI change: the old URI is rejected at authorize.
- Anti-escalation:
  - a manager without `iam-administrator` cannot reset or deactivate an administrator;
  - the last administrator cannot be deactivated or deleted.

## Docs

- `docs/reference/packages/NEvo.Iam.Identity.md`: management operations, permissions,
  audit coverage.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
