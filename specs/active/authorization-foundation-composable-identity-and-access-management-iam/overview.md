---
id: spec.authorization-foundation-composable-identity-and-access-management-iam
type: change
title: "Authorization Foundation & Composable Identity and Access Management (IAM)"
status: draft
change: authorization-foundation-composable-identity-and-access-management-iam
---

# Authorization Foundation & Composable Identity and Access Management (IAM)

## Context

## Goal

<!-- Initial goal captured when this specification was created; refine or rewrite it freely. -->

Redesign Nevo's authorization foundation and establish a composable Identity and Access Management (IAM) solution that supports applications ranging from simple standalone services and modular monoliths to distributed, multi-tenant SaaS platforms.

Provide a consistent, type-safe and developer-friendly authorization model covering permission definitions, roles, grants, data scopes, execution context, message and handler authorization, resource-level access control, and query-level data filtering.

Separate authentication, access management, access resolution and authorization enforcement, allowing applications to use local, claims-based, remote or distributed access providers without coupling business logic to a particular IAM implementation.

Establish reusable IAM capabilities built on Nevo, ASP.NET Core Identity and OpenIddict, supporting embedded and standalone deployments, centralized permission discovery and management, user and role administration, tenant-aware access assignments, and integration with external identity providers such as Microsoft Entra ID and Keycloak.

Ensure secure defaults, standards-based interoperability, explicit trust boundaries and an evolutionary architecture that enables future SaaS capabilities without imposing unnecessary dependencies or infrastructure on simpler applications.

Evaluate the existing Nevo implementation and the attached design documents, validate the proposed developer experience, compare architectural alternatives, and establish a coherent solution with explicit trade-offs, security guarantees and a migration strategy.

## Non-goals

## Constraints

## Affected Areas

## Acceptance Criteria & Verification
