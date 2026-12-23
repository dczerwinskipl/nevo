# Owner decision: MFA enrollment of privileged accounts (identity-sign-in-mfa)

Asked in the Session during the implement step, attempt 1. `task.md` says a privileged account without MFA gets no session,
and also names "an enrollment path for an authenticated enrollment flow"; a bootstrap or reset administrator could never
enroll.

## Decision (owner, verbatim)

> Approve the enrollment-only authentication flow with the following requirements:
>
> - Use a dedicated authentication scheme and a short-lived enrollment cookie (5 minutes).
> - The enrollment identity must never be accepted as a normal authenticated application identity.
> - Return an explicit MfaEnrollmentRequired sign-in outcome rather than a generic authentication failure.
> - Enrollment credentials must not authorize IAM management, application APIs, OAuth token issuance or other account operations.
> - Protect enrollment endpoints against CSRF, replay and brute-force attempts.
> - For privileged accounts, require an explicitly authorized enrollment or recovery mechanism. Password possession alone must not authorize MFA enrollment following an administrative reset.
> - Bootstrap must support secure initial administrator enrollment without requiring an existing authenticated administrator.
> - Verify the newly enrolled authenticator before completing enrollment.
> - Invalidate enrollment credentials after successful completion, expiration or relevant account security changes.
> - Audit enrollment, reset and recovery operations without exposing secrets.
>
> Reuse ASP.NET Core Identity capabilities wherever possible. Do not build a parallel identity infrastructure unnecessarily.
>
> Update the specification, public contracts and integration tests. Continue implementation.

This replaces, for this case, "the UI shows the generic failure plus an enrollment path" in `task.md` and the row
"Failed, LockedOut, NotAllowed, or any Left" as the only non-success outcomes of §7b step 5.

## How it is implemented

Public contract changes against the api-draft:

- `IamSignInResult.MfaEnrollmentRequired` (new value). UI: show the enrollment page.
- `IIamAccountSelfService.BeginMfaEnrollmentAsync(string? authorizationCode, CancellationToken)` (new parameter).
- `IIamMfaEnrollmentAuthorization.CreateCodeAsync(userId, CancellationToken)` (new). Trusted host code only; no
  authorization check of its own.
- `IamAccountOperationException`, `IamRateLimitExceededException` (new).
- `IamIdentityOptions`: `MfaEnrollmentLifetime`, `MfaEnrollmentCodeLifetime`, `BootstrapMfaEnrollmentCode`,
  `PasswordResetTokenLifetime`, `AccountRequestLimit`, `AccountRequestWindow`.
- Cookie scheme `Nevo.Iam.MfaEnrollment`.

Mechanisms (ASP.NET Core Identity reused):

- Cookie authentication for the enrollment scheme; the pending enrollment (ticket hash, security stamp, expiry,
  authorized) is in Identity's user token store, so no model or migration change.
- Authorization code: an Identity data-protection token bound to the security stamp.
- Bootstrap: the configured secret, only for `Iam:Bootstrap:AdministratorSubject` and only until its first completed
  enrollment.
- The MFA rule is also applied at the authorize endpoint and on code and refresh exchange (`amr=mfa`), so a session
  obtained before the account became privileged gets no token.

## Open for later Tasks

- `identity-management-ops`: the MFA reset must remove the authenticator and recovery codes but keep the
  `[NevoIam]`/`MfaEnrolledOnce` user token (it ends the bootstrap code); the authorized command that issues an enrollment
  code should use `IIamMfaEnrollmentAuthorization`. An account deletion removes the marker with the account.
- Account creation (including the bootstrap administrator's account) has no public path until that Task.

## Specification documents still to update

This Turn may write Task documents only. To apply: `architecture.md` §7a (MFA paragraph) and §7b steps 3 and 5 and T26;
`api-draft.md` "DI registration & configuration"; `decisions.md` (record this decision).
