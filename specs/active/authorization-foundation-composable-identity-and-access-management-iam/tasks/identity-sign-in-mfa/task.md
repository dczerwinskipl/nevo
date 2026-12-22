# NEvo.Iam.Identity: sign-in, MFA two-step, account self-service and the reference login UI

Replaces `identity-sign-in-flows`, with the same scope, except that the MFA rule now uses the
one effective-access computation of `iam-effective-access` (DEC-23, §7c). On NEvo.Audit
(DEC-22, `audit.md` §9). The
interactive account flows of `src/NEvo.Iam.Identity` (DEC-16, DEC-18, DEC-19; R-I6, R-I7,
R-S8; architecture §7a, §7b "Sign-in commit contract" and §2b).
- **One audited operation per call:** each call is one audited operation in its own
  coordinator transaction on `"nevo-iam"`, through `IAuditedExecutor` (the service-resolved
  form, policy **`TransactionPolicy.RequiresNew`** with `StoreKey` `"nevo-iam"`). Interactive
  flows stay non-CQRS and never join a caller's transaction.
- **Events:** recorded with `IAuditLog.Record`. A committed lockout counter is a `Denied`
  event, as `audit.md` §3 allows.
- **Commit and cookies:** authentication state and its audit events commit atomically.
  Cookies are written only after a confirmed commit.

## Scope

- **`IIamSignInService`**, following the sign-in commit contract in §7b steps 1–5:
  - `PasswordSignInAsync`:
    - wrong password → the counter, the lockout transition, and `authentication.failed` /
      `account.locked-out` (`Denied`) are committed; `Right(Failed / LockedOut)`; no
      cookie;
    - locked out or not allowed → `authentication.rejected`; no state change;
    - correct password without a second factor → the counter is reset and
      `authentication.succeeded` committed. After `Committed`, `SignInWithClaimsAsync`
      issues the application cookie;
    - correct password with MFA → `authentication.mfa-required` is committed. After
      `Committed`, the service issues **only** the `TwoFactorUserIdScheme` challenge
      (`HttpOnly`, `Secure`, `SameSite=Strict`, `IamIdentityOptions.TwoFactorChallengeLifetime`
      = 5 min) and returns `Right(RequiresTwoFactor)`.
  - `TwoFactorSignInAsync(code)`, a separate operation:
    - missing or expired challenge → `Right(Failed)`, reason `no-two-factor-challenge`;
    - wrong code → as for a wrong password;
    - valid code → commit. After `Committed`, the service clears the challenge and issues
      the application cookie with `amr=mfa`.
    "Remember this browser" is not offered.
  - `SignOutAsync`.
  - Any transaction failure (audit insert, checkpoint, uncertain commit, cancellation) →
    `Left`, and **no cookie of either scheme**.
  - "Committed" is read from the operation's own owned transaction (the foundation's
    completion state), never inferred.
- **`IIamAccountSelfService`:**
  - `ChangePasswordAsync` (a refreshed sign-in only after commit);
  - `RequestPasswordResetAsync`, with the same response for unknown accounts;
  - `ResetPasswordAsync`, with single-use, time-limited tokens;
  - `BeginMfaEnrollmentAsync` / `CompleteMfaEnrollmentAsync` (recovery codes shown once,
    never logged or audited);
  - `RemoveMfaAsync`;
  - each is audited, each runs with `TransactionPolicy.RequiresNew`.
- **Account protections (§7a):**
  - an Identity password policy and lockout settings, validated at startup;
  - rate limiting on login, password-reset and MFA endpoints;
  - antiforgery and secure cookie settings;
  - **MFA rule:** outside Development, an account whose effective access contains any IAM
    management permission must complete the second factor. Compute it with
    `IamEffectiveAccess.ReadSubjectAsync` and `Evaluate`, then test the effective grants with
    `IamDefinitions.IsManagementPermission` (§7c), never an id prefix. Without MFA enrolled it
    gets no session. The refusal is audited, and the UI shows the generic failure plus an
    enrollment path for an authenticated enrollment flow.
- The raw `SignInManager`/`UserManager` write paths are not used by the UI. They are rejected
  by the guard outside operations (T9).
- **Reference login UI** in the identity example host (replaced in
  `identity-protocol-host`):
  - pages for password, second factor, password reset and MFA enrollment;
  - all with antiforgery;
  - implementing exactly the UI-contract table of §7b step 5: `Succeeded` → redirect;
    `RequiresTwoFactor` → the second-factor page; everything else → one generic failure.

## Tests (`tests/NEvo.Iam.Identity.Tests`, SQLite file database, fresh-scope checks)

- **T19:** lockout across new scopes and HTTP contexts; no cookie on any failure response.
- **T6, failed-login case** (the interactive contract of §7b step 1, not a rollback): a wrong
  password commits atomically, in the operation's own transaction, both the incremented
  `AccessFailedCount` and the `authentication.failed` (`Denied`) success-path audit record
  carrying the operation's `OperationId`. Both are visible from a fresh scope. **No**
  independent failure record is written for it (the NEvo.Audit observer classifies the
  committed `Right(Failed)` as rule 4), and no cookie is issued. Under an uncertain commit,
  reconciliation finds the committed `Denied` event by `OperationId` and `Source =
  Operation` and writes no `OutcomeUnknown` record (`audit.md` A18).
- **T20:** a successful sign-in with an audit fault and with a commit fault (both T15
  variants) → `Left` and no `Set-Cookie`.
- **T26:** the MFA two-step, including the **host UI end-to-end** over `WebApplicationFactory`
  with a fake `TimeProvider`:
  - the correct password renders the second-factor page;
  - a valid TOTP code redirects, and the next request is authenticated;
  - a wrong password renders the same generic failure as an unknown user.
- **RequiresNew:** a sign-in invoked while a caller's transaction is active commits
  independently, and the caller's later rollback does not undo the counter or its audit.
- **Self-service:**
  - a reset for an unknown account gets the same response as a known one;
  - a used or expired reset token fails;
  - MFA enrollment, removal and recovery-code use are audited without codes;
  - a POST without antiforgery is rejected;
  - the rate limiter rejects bursts.
- **MFA rule:** in a Production-environment test host, a privileged account without TOTP
  gets no session (audited); with TOTP it succeeds. A non-privileged account needs no MFA, and
  neither does one that holds only an application permission whose id starts with `iam.`, if
  the registry allows such an id.

## Docs

- `docs/reference/packages/NEvo.Iam.Identity.md`:
  - the sign-in and self-service services and the UI contract;
  - that a host login UI must use `IIamSignInService`/`IIamAccountSelfService`;
  - the MFA rule and the protections.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
