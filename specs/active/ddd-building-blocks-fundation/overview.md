---
id: spec.ddd-building-blocks-fundation
type: change
title: "Ddd building blocks fundation"
status: draft
change: ddd-building-blocks-fundation
---

# Ddd building blocks fundation

## Context

## Goal

<!-- Initial goal captured when this specification was created; refine or rewrite it freely. -->

Introduce modern, lightweight and optional Domain-Driven Design foundations into the NEvo .NET framework, supporting state-based domain models alongside the existing Event Sourcing capabilities.

Design the solution using the capabilities of modern C# and .NET, preferring native language features and existing framework mechanisms over unnecessary abstractions, dependencies and boilerplate.

Provide practical support for entities, aggregate roots, value objects, strongly typed identifiers, domain events and integration events. Establish clear separation between private domain events and public integration contracts, including event registration, dispatch, explicit mapping, transactional consistency and reliable delivery through the existing NEvo infrastructure.

Evaluate and document the appropriate use of domain services, domain policies, factories, repositories, specifications and other established DDD patterns. Introduce reusable framework building blocks only where they provide measurable practical value. Otherwise, demonstrate these patterns through idiomatic application code.

Maintain compatibility with existing NEvo concepts, including functional error handling, monads, vertical slices, CQRS, modularity, authorization, messaging and transaction management. Avoid duplicating existing framework capabilities or requiring DDD in applications that do not need it.

Refactor the Booking System example into a reference implementation of high-quality NEvo application architecture. Preserve its existing business behavior and deployment models while improving domain modeling, encapsulation, separation of responsibilities, readability and testability. Apply rich domain models where justified by business complexity, and retain straightforward CRUD and query-oriented implementations elsewhere.

Establish and document consistent unit testing standards, including descriptive UnitOfWork_StateUnderTest_ExpectedBehavior test names and clear Arrange–Act–Assert or Given–When–Then test structure. Apply these standards to the refactored example and new framework functionality. Simplify tests where possible while preserving meaningful coverage of business invariants, integration contracts, transaction semantics and failure scenarios.

The resulting framework APIs and Booking example should serve as a practical, maintainable reference for building modern .NET applications with NEvo, demonstrating when to use DDD and, equally importantly, when not to use it.

## Non-goals

## Constraints

## Affected Areas

## Acceptance Criteria & Verification
