---
id: guides.iam-security-and-deployment
type: product
title: IAM security and deployment
status: current
summary: >
  The security model of embedded IAM: account protections and the MFA rule, what is and is not audited, who owns which
  protection, the production checklist of the host, bootstrap and recovery, starting several hosts and upgrading the
  administrator role.
read_when:
  - deploying a host with NEvo.Iam or NEvo.Iam.Identity to production
  - reviewing the security of embedded IAM
  - bootstrapping or recovering administrators
---

# IAM security and deployment

## Goal

Know what embedded IAM protects, what the host still has to do, and how to operate it.

## Prerequisites

[Authorization](authorization.md), [`NEvo.Iam`](../reference/packages/NEvo.Iam.md) and, for local accounts,
[`NEvo.Iam.Identity`](../reference/packages/NEvo.Iam.Identity.md).

## Who owns what

| Owner | Responsibility |
|---|---|
| Identity module (`NEvo.Iam.Identity`, ASP.NET Core Identity) | Account lifecycle and account protection |
| Authentication integration (`NEvo.Iam.Identity`, OpenIddict and cookies) | Token and session security |
| Host | HTTPS, certificates and secrets, infrastructure protection and infrastructure audit |

NEvo implements no protocol or cryptography of its own. With an external identity provider, accounts and tokens are that
provider's responsibility; NEvo.Iam still enforces its authorization rules.

## Account protections

For local accounts: password policy, lockout across the password and second factor, rate limits on sign-in, password
and token endpoints, password reset that does not reveal whether an account exists, deactivation, revocation of sessions
and refresh tokens, antiforgery-ready sign-in services and secure cookies. Details:
[Account protections and audit](../reference/packages/NEvo.Iam.Identity.md#account-protections-and-audit).

**The MFA rule.** Outside Development an account whose effective access contains any IAM management permission must use
a second factor:

- it gets no session or token without one, and a password-only session obtained before the grant has no management
  access at once and ends at the next security-stamp validation
  ([MFA](../reference/packages/NEvo.Iam.Identity.md#mfa));
- management access needs `amr` = `mfa` in every host with NEvo.Iam. An external identity provider must send it, or the
  host maps its claim where it validates the token
  ([rule](../reference/packages/NEvo.Iam.md#management-access-needs-mfa));
- a service client (client credentials) and `system` jobs are not affected.

## Audit coverage

| Audited | Where |
|---|---|
| Account creation, deactivation, reactivation, deletion; administrative password and MFA resets; session revocation | [Management](../reference/packages/NEvo.Iam.Identity.md#management) |
| Successful, failed and rejected sign-in, lockout, password change and reset, MFA enrollment, recovery-code use and removal | [Account audit actions](../reference/packages/NEvo.Iam.Identity.md#account-protections-and-audit) |
| Client registration, redirect URI changes, secret rotation, deletion | [Management](../reference/packages/NEvo.Iam.Identity.md#management) |
| Roles, assignments, direct grants, template proposals, catalog changes | [Management commands and queries](../reference/packages/NEvo.Iam.md#management-commands-and-queries) |
| Every bootstrap, recovery and system role upgrade | [Bootstrap](../reference/packages/NEvo.Iam.md#bootstrap-and-recovery) |

A successful change and its record commit together. A denied or failed operation leaves one record in its own
transaction, so it survives the rollback. Records hold the actor, the target, the operation and outcome, the time, the
application and correlation data. They are append-only and reading them needs `iam.audit.read`.

**Never recorded:** passwords, tokens, client secrets, private keys, recovery or enrollment codes.

**Not audited one by one:** token issuance and validation, access resolution and successful reads. A request that is
rejected before dispatch (for example one ASP.NET Core cannot bind) is not audited either. Certificate replacement and
deployment or configuration changes are invisible to IAM; audit them in your infrastructure.

## Production checklist

- **HTTPS** everywhere. A TLS-terminating proxy must forward the original scheme.
- **Certificates.** Provide signing and encryption certificates, protect them, and
  [rotate](../reference/packages/NEvo.Iam.Identity.md#certificate-rotation) them with the retiring list.
- **Data Protection keys** (cookies, antiforgery): protect them and share them between instances.
- **Secrets.** Client secrets, certificate passwords and connection strings come from a secret store and are rotated.
- **Trusted redirect URIs.** List every client's redirect and post-logout URI in `Iam:Identity:TrustedRedirectUris`.
  Outside Development an empty list trusts nothing, so only client credentials work
  ([rules](../reference/packages/NEvo.Iam.Identity.md#trusted-redirect-destinations)).
- **Database.** Restrict access to the `iam` schema, protect the append-only audit table with database permissions, and
  back it up.
- **Proxy and rate limits.** Configure forwarded headers, or every client shares the proxy's bucket. The limiter is per
  instance; add a limit at the proxy for a cluster.
- **E-mail.** Register an `IEmailSender<IamUser>` that queues its messages.
- **Monitoring.** The `nevo-audit` health check and `nevo.audit.failure_write_errors{store="nevo-iam"}`.
- **Migrations** are applied before any host starts.

See also [Production obligations of the host](../reference/packages/NEvo.Iam.Identity.md#production-obligations-of-the-host).

## Operating it

### First administrator

1. Set `Iam:Bootstrap:AdministratorSubject` (and `Iam:Bootstrap:Grants` for the business permissions that
   administrator must be able to delegate). Bootstrap creates no account and no password.
2. Outside Development, the first administrator enrolls a second factor with
   `Iam:Identity:BootstrapMfaEnrollmentCode` from a secret store. Remove it afterwards
   ([enrollment](../reference/packages/NEvo.Iam.Identity.md#mfa)).

**All administrators lost:** set a new `Iam:Bootstrap:Nonce` and restart
([Bootstrap and recovery](../reference/packages/NEvo.Iam.md#bootstrap-and-recovery)). Configuration access to the host
is the trust anchor.

**A lost second factor:** follow
[Recovering a lost second factor](../reference/packages/NEvo.Iam.Identity.md#recovering-a-lost-second-factor). Send the
enrollment code over a channel other than the password and the e-mail.

### Starting several hosts together

Hosts of one application may start at once, on a new database or with a new version. Each repeats the startup
synchronization on a recognized conflict, at most 5 times. The `Failed` audit records of lost attempts are expected
([details](../reference/packages/NEvo.Iam.md#catalog-role-templates-system-role-and-access-provider)).

### Approving a system role upgrade

When a module adds management permissions, an existing database only gets a proposal that nobody can apply by command.
Take the version from the startup Warning, set `Iam:SystemRoleUpgrade` to it, restart, and check for the
`iam.system-role.upgraded` record. **Every holder of `iam-administrator` gets the new permissions**
([Upgrading the system role](../reference/packages/NEvo.Iam.md#upgrading-the-system-role)).

## Constraints and failure modes

- Access tokens already issued stay valid until they expire, also after revocation or deactivation.
- SQL Server and SQLite are the only verified providers.
- [Known issues](../project/known-issues.md) lists the current gaps.
- An inbox in another database does not deduplicate IAM commands
  ([Several databases in one host](inbox-outbox.md#several-databases-in-one-host)).

## Verification

Before going live, check on the deployed host: a password-only session gets `403` on `/iam`; an unlisted redirect URI is
refused; the health check is healthy; a denied command appears in `GET /iam/audit?take=100`.

## Next steps

[Audit](audit.md) and the [booking system walkthrough](example-app-walkthrough.md).
