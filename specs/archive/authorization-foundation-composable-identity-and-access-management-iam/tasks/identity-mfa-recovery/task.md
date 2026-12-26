# NEvo.Iam.Identity: failure counter and MFA recovery

Two gaps in finished code of `src/NEvo.Iam.Identity` (architecture §7f): the lockout does not limit
guessing of the second factor (DEC-30; owner decision 81da4e3a on note 46aa05ef), and an
administrator cannot complete an MFA recovery (DEC-33, note 6a8811e5). It runs after
`iam-mfa-enforcement`. The enrollment-only sign-in (DEC-29) already exists and stays.

## Scope

**Failure counter (DEC-30).** It is reset only when the **whole** sign-in succeeds.
`PasswordSignInAsync` resets it only when it returns `Succeeded`, not for `RequiresTwoFactor` or
`MfaEnrollmentRequired`. `TwoFactorSignInAsync` resets it after a valid code, as before. A completed
enrollment and `ResetAccountPassword` still clear it. `ResetAccountMfa` neither clears it nor ends a
lockout.

**Enrollment code (DEC-33).**
- **`IssueMfaEnrollmentCode`** (`iam.accounts.manage`), `POST /accounts/mfa-enrollment-code`, with the
  shapes in the api-draft. The endpoint generates 32 random bytes (Base64Url), passes them to the
  command and returns the code in that one response, with `Cache-Control: no-store`, only after the
  commit. `ToString()` leaves the code out. The handler refuses a code of another form.
- **Store:** only the SHA-256 hash, with the expiry, the security stamp and the issuer, in Identity's
  user token store (`[NevoIam]`/`MfaEnrollmentCode`). One entry per account, so a new code replaces
  the previous one. No table changes. `IIamMfaEnrollmentAuthorization.CreateCodeAsync` stays for
  trusted host code and uses the same store; remove the data-protection token provider that
  issues today's codes.
- **Validity:** that account only, `MfaEnrollmentCodeLifetime`, and until the security stamp changes.
- **Issuing is refused** for an unknown or deactivated account, one with MFA still enabled, one
  without a password, and the actor's own account.
- **Anti-escalation:** password reset, MFA reset and issuance share one check (`PrincipalGuard`).
  It is repeated when the code is used, against the stored access of the issuer and the account
  (`IamEffectiveAccess`, `AntiEscalationGuard.Covers`). The issuer must still be usable, hold
  `iam.accounts.manage` and cover every grant of the account; an unregistered permission fails
  closed. Codes of `CreateCodeAsync` have no issuer and skip only this repeated check.
- **Use:** only together with the enrollment cookie. Consuming the code, starting the enrollment and
  the audit record commit in one transaction; Identity's concurrency stamp lets only one of two
  simultaneous uses commit. A wrong, expired, used, replaced or no longer covered code gives the
  same `EnrollmentNotAuthorized`, is compared in constant time and counts towards the lockout.
  `AccountRequestLimit` applies.
- **Audit:** `mfa.enrollment-authorized` (actor, account, expiry); `mfa.enrollment-started` with the
  kind of authorization and the issuer; `mfa.enrollment-failed` with a reason. No record or log
  contains a code or its hash.
- No sender and no delivery extension point is built.

## Tests (`tests/NEvo.Iam.Identity.Tests`)

The expected results in architecture §7f are binding. Check results through a fresh scope.

| # | Test |
|---|---|
| H1 | Wrong second-factor codes with the correct password entered between them → locked out at the threshold; a complete sign-in resets the counter |
| H2 | H1 with wrong enrollment codes and `MfaEnrollmentRequired` → locked out |
| H10 | The full recovery flow, with and without the password steps → works; the code is in that one response only, and in no audit record, log entry or table |
| H11 | A code used twice, twice at once (**SQL Server**, trait `Category=SqlServer`), after expiry, after a newer code, after a password or MFA reset, after a completed password reset, for another account, without the password → refused; of two uses at once exactly one succeeds |
| H12 | Issue for an account with more access than the actor, the actor's own, one with MFA enabled, without a password, or deactivated → refused, one failure record, no code stored |
| H13 | After issuing: the account gains access the issuer lacks; the issuer loses access; the issuer is deactivated → the code is refused |
| H14 | An audit fault while issuing and while consuming → nothing changes, no code is returned, and the unused code still works |

- H1 and H2 are regression tests: show that they fail against the code before the change.
- H11 "at once" uses a deterministic barrier, never timing.

## Docs

- `docs/reference/packages/NEvo.Iam.Identity.md`: the lockout rule; the recovery flow step by step in
  its required order, the separate channel for the code, and the remedy when an MFA reset has made
  the password link invalid (run `ResetAccountPassword` again). Remove the limitation "no
  management command issues a code".
- `docs/usage/authorization.md` (IAM section): the recovery flow in short, with a link.
- `docs/development/testing-strategy.md`, "SQL Server tests": name H11.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
- `dotnet test tests/NEvo.Iam.Identity.Tests --filter Category=SqlServer` against a real server.
  Report which one. Skipped tests do not count as verified.
