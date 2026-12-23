# NEvo.Iam.Identity: account, session and OAuth client management

Replaces `identity-admin-operations`, with the same scope, now also following the
effective-access and role-revision rules (DEC-23 §7c, DEC-25 §7d) and using the approved
system-role upgrade (DEC-26 §7e). On NEvo.Audit (DEC-22,
`audit.md` §9). Administrative operations of `src/NEvo.Iam.Identity` (DEC-16, DEC-18, DEC-19; R-I6,
R-I7, R-S8; architecture §7a "Management surface", §7b and §2b).
- **Authorization:** NEvo authorization.
- **Execution:** they run as IAM commands on the `"nevo-iam"` store
  (`[Transactional(StoreKey = IamPersistence.StoreKey)]`). Each command handler is an audited
  operation (`[Audited("<operation>")]`, NEvo.Messaging.Audit stages 150/460).
- **Audit:** events go through `IAuditLog`. Failure records come from the NEvo.Audit observer,
  once per root.

## Scope

- **Permissions** contributed by `NEvo.Iam.Identity`, all unscoped: `iam.accounts.read`,
  `iam.accounts.manage` and `iam.clients.manage`. They are added to the `iam-administrator`
  system template through the hook of `iam-catalog-and-provider`. On an existing database this
  follows the G2 proposal rule; nothing is granted silently. They are IAM management
  permissions and are rejected in bootstrap grants (DEC-17).
  **Existing databases (DEC-26, §7e):** the role gets them through the host-approved upgrade of
  `iam-system-role-upgrade` (`Iam:SystemRoleUpgrade` names the exact version). This Task adds no
  second mechanism and no exemption: an administrator still cannot apply the proposal.
- **CQRS commands and queries**, each with `[RequirePermission<…>]`. Finalize the shapes here
  and record them in the package doc; wire DTOs use string ids only.
  - **Account lifecycle:**
    - create an account (no default credentials; the password is set through a reset
      link);
    - deactivate, reactivate and delete an account;
    - list and get accounts (no credential data).
  - **Credentials:**
    - administrative password reset (a reset-token flow, never a plaintext password);
    - MFA reset (removes the authenticator and recovery codes, and forces
      re-enrollment).
  - **Revocation:** an account's sessions and refresh tokens (security stamp plus OpenIddict
    token and authorization revocation through the mechanism chosen in
    `identity-protocol-host`, running inside the operation).
  - **OAuth clients:**
    - register a client;
    - change its redirect URIs;
    - rotate its secret (returned once; never stored in clear, logged or audited);
    - delete a client;
    - list clients (no secrets).
    These use the internal client operation of `identity-protocol-host`.
- **Anti-escalation** (as in `iam-management-commands`):
  - an actor cannot manage an account that holds grants beyond the actor's own. The account's
    grants come from `IamEffectiveAccess.ReadSubjectAsync` and `Evaluate` (§7c), never from a
    second computation;
  - the last holder of `iam-administrator` cannot be deactivated or deleted;
  - an operation that changes role assignments (for example, a deletion that removes them)
    follows the "Rule for later operations" in §7d. It never uses bulk DML on the role,
    role-permission or assignment tables.
- **Audit (DEC-16, DEC-18):**
  - every success records `IAuditLog` events with its own `OperationId`;
  - denials and failures are classified and recorded once by the NEvo.Audit observer, never
    written directly.
- **Endpoints:** `MapNevoIamIdentity()` exposes these operations under the IAM prefix. Status
  mapping follows the Messaging.Web convention (403/404/500) without a new package reference.

## Tests (`tests/NEvo.Iam.Identity.Tests`, SQLite file database, fresh-scope checks)

- **§7b:**
  - **T1:** create a user and reset a password;
  - **T3:** an Identity change with a faulting success-audit insert;
  - **T5:** T3 and T4 checked through a new service-provider scope;
  - **T6, rollback cases:** a denied management command, and the injected T3 and T4
    success-audit faults. For each, the operation's transaction rolls back, and exactly one
    independent failure record (`Denied`, or `Failed` with reason `audit-write-failed`)
    is visible from a fresh scope. It was written after the `ROLLBACK`, and none of the failed
    context's tracked entities are persisted. The failed-login part of T6 is **not** a
    rollback case: it is verified in `identity-sign-in-mfa` together with T19;
  - **T10:** the failure audit store is unavailable for a denied command → the original
    403, plus the Error log, the counter and `Degraded` health.
- **Each operation:**
  - unauthenticated → 401;
  - missing permission → 403, with exactly one `Denied` record;
  - granted → success, with a success record holding actor, subject or resource,
    operation, outcome, timestamp, correlation and `OperationId`.
- **Revocation and deactivation:**
  - deactivation blocks sign-in and refresh;
  - revocation invalidates existing refresh tokens and sessions;
  - an MFA reset forces re-enrollment for a privileged account.
- **Clients:**
  - after secret rotation the old secret fails and the new one works, and the secret
    appears in no audit record or log;
  - after a redirect URI change the old URI is rejected at authorize.
- **Anti-escalation:**
  - a manager without `iam-administrator` cannot reset or deactivate an administrator;
  - the last administrator cannot be deactivated or deleted.
- **System-role upgrade with the real permissions (§7e):** a database first started without
  `NEvo.Iam.Identity`, with one current and one revoked administrator, then started with it:
  - without the setting: the role is unchanged, the Warning names the version and the three
    permissions, and the account and client operations are denied (403);
  - with the matching version: the current administrator can use them, and the revoked one
    cannot.

## Docs

- `docs/reference/packages/NEvo.Iam.Identity.md`: management operations, permissions and
  audit coverage; adding the package to an existing database (link the upgrade section of
  `NEvo.Iam.md`).

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
