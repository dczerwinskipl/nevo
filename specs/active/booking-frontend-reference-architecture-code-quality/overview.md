---
id: spec.booking-frontend-reference-architecture-code-quality
type: change
title: "Booking Frontend Reference Architecture & Code Quality"
status: draft
change: booking-frontend-reference-architecture-code-quality
---

# Booking Frontend Reference Architecture & Code Quality

## Context

## Goal

<!-- Initial goal captured when this specification was created; refine or rewrite it freely. -->

Bring the Booking example to the level of a reference NEvo application, demonstrating idiomatic React and TypeScript architecture, clean separation of responsibilities between frontend and backend, and proper use of NEvo UI.

Engineering standards

- Apply Vertical Slice Architecture organized around use cases and cohesive features rather than technical categories.
- Build small, cohesive React components focused on presentation and user interaction.
- Design hooks around specific behaviors, with explicit responsibilities, state ownership and lifecycle.
- Extract business-independent calculations, presentation rules and data transformations into pure, independently testable functions.
- Clearly separate server state, URL state, local UI state and asynchronous operation state.
- Maintain strong typing throughout API contracts, routing, search parameters and state models. Avoid unjustified type assertions and workarounds.
- Provide consistent handling of mutations, errors, permissions, concurrency, idempotency, retries and cache synchronization.
- Keep business rules, invariants and business process orchestration in the backend. The frontend is responsible for presentation, interaction and UI orchestration.
- Use the capabilities of the existing React, TypeScript, TanStack Query, TanStack Router and NEvo UI stack.
- Prefer composition, explicit dependencies and simple implementations over premature abstraction, unnecessary indirection and generic frameworks.

Observations from the previous audit

The following observations were identified before the Booking DDD refactoring. Revalidate each observation against the current implementation rather than assuming it remains valid.

- Hooks such as "useReservationActions", "useHoldNewDates", "useReservationRequest", "useHotelChange" and "useRoomChange" combine multiple responsibilities.
- The "reservations/details" slice contains several independent business operations whose boundaries should be reconsidered.
- Components such as "ReservationContent" and "RoomsPage" combine presentation, navigation, data preparation and operation coordination.
- Asynchronous operation state is distributed across "useState", "useRef" and TanStack Query, requiring manual synchronization.
- The frontend orchestrates business processes, particularly reservation recreation, and compensates for limitations of existing backend contracts.
- Reading the current entity before submitting a command does not guarantee that the operation applies to the exact version the user has seen.
- Synchronization between NEvo UI panels and the router is unnecessarily complex and depends on component lifecycle, animation timing and execution order.
- Routing relies on multiple "as never" assertions, manual URL interpretation and duplicated route definitions.
- Error handling and cached data interpretation are inconsistent in some areas, particularly after permission changes.
- Architectural tests enforce boundaries between features but do not sufficiently enforce cohesion and dependency direction between individual operations.
- Automated enforcement of React engineering standards, including React Hooks rules, is incomplete.

Scope

Perform a comprehensive audit of the current Booking implementation, design the target architecture and refactor the entire application wherever necessary.

The observations above are starting points, not an exhaustive list of required changes.

Backend implementation and API contract changes are permitted when they establish correct ownership of responsibilities, improve correctness or eliminate unnecessary frontend complexity.

Consider improvements to NEvo UI when application-level workarounds reveal missing or inadequate design system capabilities. Changes to public framework APIs or NEvo UI contracts require explicit owner approval.

Preserve existing functionality, accepted UX, accessibility, responsive behavior, light and dark themes, localization, and compatibility with the supported monolith

## Non-goals

## Constraints

## Affected Areas

## Acceptance Criteria & Verification
