---
id: adr.0002-authorization-model
type: adr
title: Grant-centric authorization model
status: current
date: 2026-12-21
supersedes: ~
superseded_by: ~
---

# ADR-0002: Grant-centric authorization model

## Status

Accepted

## Context

The earlier authorization packages matched a permission name in a per-handler validator written by the application. A
check could not be turned into a data filter, the declared permission name was not enforced, and roles with data scopes
could be combined in a way that widened access.

The framework needs one model that serves a single service with roles from token claims, locally configured roles, and
an embedded Identity and Access Management (IAM) module, without changing application code between them. It has to
answer both "may the caller do this to this object?" and "which rows may the caller see?", stay opt-in, and keep user
context safe across message boundaries.

Nothing was deployed, so no backward compatibility was required and the three authorization packages were rewritten.

## Decision

### Grant-centric access snapshot

NEvo owns the evaluator. An access provider returns raw roles, assignments and grants for an identity; they are
normalized into a snapshot of **grants** (permission plus constraints on declared scope dimensions). One scope binding
per resource type serves point checks and query filters. ASP.NET Core Authorization is used only as an endpoint adapter
in `NEvo.Web.Authorization`.

### Grant algebra: intersection before union

- A role assignment carries a scope and optional per-permission restrictions. A restriction can only narrow the scope:
  the effective constraint is their intersection.
- Effective access is the union (OR) of the grants of all assignments and direct grants. Within one grant the dimensions
  are combined with AND. Grants are never merged, so correlated dimensions stay correlated.
- A grant that constrains a dimension the permission does not declare does not apply. A declared dimension the grant
  omits gives no access unless the grant is explicitly unrestricted.
- There is no explicit deny and no inheritance.

### Context propagation

- Identity (actor and optional subject) is established in process, and the access snapshot is resolved lazily.
- Across processes nothing is propagated today. `NEvo.Messaging` strips the reserved `nevo-auth-*` headers at ingress,
  persist and restore, and with message authorization installed an inbound one is rejected. A consumer runs under its
  own identity.
- A signed delegation token is the designed way to carry a subject later. A plain trusted header is not used.

## Alternatives considered

| Alternative | Why not |
|---|---|
| A policy-centric model on ASP.NET Core Authorization | Resource policies do not produce data filters, and the core would depend on ASP.NET Core |
| A decision point with partial evaluation | A policy language and a translator are much more than the current levels need |
| Plain role checks with per-handler validators (the earlier design) | No filtering, unenforced permission names, and widening when roles are combined |
| Deny rules and role inheritance | Filters would need negation; both can be added later in the one effective-access computation |
| Trusting a user-context header between services | Anyone who can reach the endpoint or the outbox could name any user |

## Consequences

- Handlers express authorization with `[RequirePermission<T>]`, `IAuthorizer` and authorized queries. The same code
  runs under claim roles, local roles and embedded IAM; only registration differs.
- Filtering works only through the framework's query terminals and supported query providers. Raw SQL is outside the
  guarantee.
- A grant can be stale for at most `AccessSnapshotMaxAge` (five minutes by default).
- A revocation or a new kind of constraint has to be understood by the whole core, so new constraint kinds are
  deliberate core changes and unknown ones fail closed.
- Services that need the end user's identity downstream have to wait for signed delegation.

## Related

- [`NEvo.Authorization`](../reference/packages/NEvo.Authorization.md) and the
  [authorization guide](../usage/authorization.md).
- [IAM extensibility](../development/iam-extensibility.md): what is designed and not built.
