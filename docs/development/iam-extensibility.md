---
id: development.iam-extensibility
type: architecture
title: IAM extensibility and remote access (design only, not built)
status: draft
summary: >
  Not built. The direction for extending NEvo authorization and IAM: five separate concepts and the trusted execution
  context, the requirements an extension of NEvo.Iam has to meet, the remote access contract draft and standalone
  composition, and the effective-access rule contributors must keep today.
read_when:
  - adding tenancy, organization, hierarchy or another access model
  - changing how NEvo.Iam computes effective access
  - designing a remote access provider, delegation or a standalone IAM service
---

# IAM extensibility and remote access

> **Not built.** Apart from the [effective-access rule](#effective-access-rule-for-contributors), nothing on this page
> exists in the code. Type names are working names; the public contract is decided in the Specification that delivers
> the first extension. Do not write code, configuration or consumer documentation against it.

NEvo.Iam is meant to be an extensible IAM framework with a built-in role-based implementation, not a closed
implementation of one access model. Every extension is opt-in and lives in its own package or registration. An
application that installs none meets none of these concepts.

## Five separate concepts

| Concept | Question it answers | Example | Where it lives |
|---|---|---|---|
| Execution identity | Who executes, and for whom? | `user:anna` | `ExecutionIdentity` (built). It never carries a tenant, organization or position |
| Trusted execution context | In which validated setting does it run? | tenant `T1`, acting for unit `sales` | The authorization frame, next to the identity (not built) |
| Assignment source | Why does a principal have access? | a role, a membership, a position in an HR system | Behind the access provider |
| Permission scope | Which data does a grant cover? | `company` in {A, B} | Grant constraints on scope dimensions (built) |
| Isolation boundary | What can no grant ever cross? | rows of tenant `T1` only | A separate filter and write check that reads the trusted context (not built) |

One business term can appear in several rows. A department can be a scope dimension, an assignment source and a context
value, and each use is modelled separately.

## Trusted execution context

The context is an immutable set of typed entries held by the frame. Tenancy would be one extension of it; no core type
gains a `Tenant` property.

- **Keys.** An extension declares a typed key with a stable, language-neutral id and an invariant wire form, like
  `ScopeDimension<T>`. A duplicate id fails startup. The core knows only keys, wire values and a fingerprint, and gives
  no key a meaning. With no extension the context is empty.
- **Establishment.** A route value, host name, header or claim is a *selection* and always untrusted. The extension
  validates it for the effective principal against its own authority and only then produces the entry. A failure returns
  `Left` before the handler runs; it never falls back to another value or to none.
- **Where.** Validation can need I/O, so it happens at an asynchronous entry point that opens a frame: HTTP middleware
  after authentication, or an explicit trusted scope in a job or consumer. Message headers never select a context.
- **Required keys.** A key can be declared required, so an operation without it fails closed.
- **Frames and snapshots.** The context is pinned in the frame. A different entry means a different frame and memo. A
  frame opened for another identity inherits no context. A key that affects access requires an access provider that
  declares it resolves by that key, or startup fails.
- **Cache identity.** A remote cache is keyed by issuer, subject, a fingerprint of **every** context entry, application
  and revision.
- **Isolation boundaries.** A boundary is enforced independently of grants, so an unrestricted grant stays inside it.
  Crossing it needs an explicit administrative context with its own permission and audit.
- **Messages.** Without delegation a consumer runs under its own identity, and a tenant id in a message body is only a
  selection to validate. With signed delegation the token carries the entries, and the receiver validates each again.
- **Audit.** The entries are captured when the audited operation starts and added to its records.

All of this is additive: no placeholder is needed in the current types.

## Requirements for later IAM extensions

| Requirement | Starting point now | Constraint on the later design |
|---|---|---|
| Generic dimensions | `ScopeDimension<T>` is application-defined; the core names no tenant or company | Keep it so. First-party dimensions belong in extension packages |
| Assignment sources | Assignments and direct grants name a principal `(kind, id)` | Model groups, units and positions separately and resolve them to principals. Do not extend `PrincipalKind`, which names who executes. Provenance names the source |
| Hierarchy and inheritance | One internal composition in NEvo.Iam | Expansion happens there, and anti-escalation evaluates the complete resulting access |
| Management policies (whom and what an administrator may change) | `iam.access.manage` and `iam.access.read` are unscoped; every operation passes anti-escalation or the read side | A policy only narrows, combined with AND, and covers reads and revocations. Do not add a dimension to the existing `iam.*` permissions: existing grants would stop applying |
| Several access sources (IAM and an HR system) | Exactly one `IAccessProvider` | One composing provider that normalizes **each source separately** and unions the grants. Concatenating raw sources is unsafe, because roles with the same id would add up. Any source failing fails the resolution |
| More IAM modules | Module hooks are internal; management permissions come only from IAM assemblies | Open them as one contract once a second module exists. A module must not remove audit, transaction or anti-escalation rules, or join `iam-administrator` on an existing database without a proposal |
| Roles per tenant or owner | `RoleId` is a global opaque string | Add a partition column next to the id; current roles get the default partition. No code parses meaning from `RoleId` |
| Large scope sets and hierarchies | Constraints are value sets translated to `IN` | A new constraint kind is a deliberate core change (algebra, coverage check, predicate, storage, wire form). Unknown kinds fail closed |

## Effective-access rule for contributors

This part is **built**, and a change to NEvo.Iam must keep it. Effective access is computed in one place, the internal
`IamEffectiveAccess`; enforcement, inspection and anti-escalation all take their source from it, and only its `Compose`
step may ever expand access. Three invariants hold: the same semantics on every path, the evaluated candidate equals
what a commit gives, and access is additive and monotone. A mechanism that breaks the third (an exclusion or a deny)
has to compare the complete access of every affected principal before and after. Details:
[How access is computed](../reference/packages/NEvo.Iam.md#how-access-is-computed).

## Levels 4 to 6: remote and standalone IAM

Not built.

- **Remote access provider.** An `IAccessProvider` in another process calls IAM over HTTP as an authenticated service.
  It applies the [MFA rule](../reference/packages/NEvo.Iam.md#management-access-needs-mfa) in the calling process, which
  knows the identity. A missing or expired cache entry triggers resolution, and a failure is a `Left`, never an allow.
- **Effective-access wire contract v1 (draft)**, language-neutral, with no CLR names:

  ```json
  { "schemaVersion": 1, "subject": {"kind": "user", "id": "user-123"},
    "application": "erp", "revision": "42", "resolvedAt": "2026-12-21T10:00:00Z",
    "grants": [ { "permission": "invoices.read",
                  "constraints": { "company": {"values": ["A","B"]} } },
                { "permission": "invoices.export",
                  "constraints": { "company": {"unrestricted": true} } } ] }
  ```

- **Delegation.** A signed, audience-bound, short-lived token (issued by IAM or by token exchange) carries the subject
  in an `nevo-auth-delegation` header and is verified before it becomes `ExecutionIdentity.Subject`.
- **Standalone composition.** A thin host composes the same `NEvo.Iam*` modules. Applications import their permission
  catalog through an authenticated manifest in place of the in-process startup synchronization. External identities are
  linked by `(issuer, subject)`, never by email.
