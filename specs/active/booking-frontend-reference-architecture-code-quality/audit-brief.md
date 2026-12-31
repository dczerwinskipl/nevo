# Brief of the owner for the audit of the examples

The words of the owner, given on 2026-12-31. Sections 1 to 9 are from the agent note `830dcd77-e56d-8307-bc71-4b8c4d47bee7`. The note was cut in section 10
when it was saved, so sections 10 to 16 are from the owner's answer in the Session. Only headings, list marks and a code block were added. What follows from it is in the
requirements R31 to R46 of the [Specification](overview.md#requirements), and the first findings are in the [audit](audit.md).

## Objective

Perform a comprehensive audit of all projects under "examples", with particular attention to the Booking application.

The objective is not merely to verify functional correctness, passing tests, compilation, or compliance with existing specifications. We need to assess the actual quality of the code, architectural consistency, readability, maintainability, the justification for existing abstractions, and the effectiveness of NEvo's public APIs.

Examples are reference implementations of the framework. They should demonstrate how to build applications using NEvo in a clean, practical, idiomatic and maintainable way.

They must not promote patterns that we would reject during a code review of a well-designed production application.

## 1. Example of an identified problem

The following implementation was found in the Booking example:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using Access = (System.Guid? Hotel, System.Func<System.Guid, System.Threading.CancellationToken, System.Threading.Tasks.Task<bool>> Allowed);

namespace NEvo.Booking.Reservations;

internal static class ReservationAccess
{
    internal static async Task<Access> CreationAsync(this IServiceProvider services, ReserveRoom command, CancellationToken ct)
    {
        if (!await AllowedAsync(services, command.HotelId, ct))
            throw new UnauthorizedAccessException();
        return (command.HotelId, (hotel, token) => AllowedAsync(services, hotel, token));
    }

    private static async Task<bool> AllowedAsync(IServiceProvider services, Guid hotelId, CancellationToken ct) =>
        (await services.GetRequiredService<IAuthorizer>().For<ManageReservations>()
            .IsAllowedAsync(new ReservationScope(hotelId), ct))
            .Match(value => value, error => throw error);

    internal static async Task<Access> ReservationAsync(this IServiceProvider services, Guid id, CancellationToken ct)
    {
        var permission = services.GetRequiredService<IAuthorizer>().For<ManageReservations>();
        (await permission.EnsureGrantedAsync(ct)).Match(value => value, error => throw error);
        var db = services.GetRequiredService<ReservationsDbContext>();
        var result = await permission.Query(db.Reservations.AsNoTracking())
            .Where(x => x.Id == new ReservationId(id)).SingleOrNoneAsync(ct);
        var found = result.Match(value => value, error => throw error);
        Guid? hotel = found.IsSome ? found.Match(x => x.HotelId.Value, () => Guid.Empty) : null;
        return (hotel, (recorded, token) => AllowedAsync(services, recorded, token));
    }
}
```

This implementation raises several concerns:

- Service Locator usage through "IServiceProvider" and "GetRequiredService".
- Hidden dependencies instead of explicit dependency injection.
- An unnecessarily complex tuple alias containing a nullable identifier and an asynchronous authorization delegate.
- Unclear naming and responsibility of "ReservationAccess".
- Immediate conversion of monadic results into exceptions.
- Redundant option handling using "IsSome", "Match", "Guid.Empty" and "null".
- Potentially inconsistent use of strongly typed identifiers.
- Mixing authorization, persistence, dependency resolution, error handling and deferred authorization within a single helper.
- A potentially unnecessary abstraction over functionality already provided by NEvo.Authorization.

However, the most important question is not how to rewrite this class.

The most important question is why this class needs to exist at all.

NEvo already provides a dedicated authorization module, permission evaluation, scoped authorization and authorized queries. Why does an application using these capabilities need to introduce an additional authorization abstraction?

Investigate the actual callers, requirements and execution paths before proposing a solution.

Determine whether this implementation is:

- A consequence of incorrect framework usage.
- A workaround for limitations in the public API.
- A consequence of poor integration between authorization and idempotency.
- An unnecessary abstraction introduced during incremental implementation.
- A genuinely necessary application-specific responsibility implemented poorly.

Do not simply replace the static class with an injected service, replace the tuple with a record, and consider the problem resolved. That would improve implementation details without necessarily addressing the underlying architectural problem.

This example is an illustration of the type of problem we want to discover throughout the codebase. The audit must not be limited to this class or to the specific issues listed above.

## 2. Challenge the existence of abstractions

Review application services, helpers, wrappers, adapters, extension methods, factories, coordinators, base classes and other abstractions introduced in examples.

For each suspicious abstraction, establish:

- What concrete problem does it solve?
- Is that problem actually present?
- Does NEvo already provide functionality that solves it?
- Does the abstraction express a meaningful business or technical concept?
- Does it simplify its callers, or merely move complexity elsewhere?
- Does it introduce unnecessary indirection?
- Could the same behavior be implemented more clearly using existing framework capabilities?
- Was it introduced to compensate for an awkward or incomplete framework API?

Pay particular attention to abstractions with generic or ambiguous names such as "Access", "Helper", "Manager", "Coordinator", "Processor", "Context", "Executor", "HandlerBase" or "Utils".

These names are not inherently incorrect, but they frequently indicate responsibilities that have not been clearly defined.

Do not assume that an abstraction is justified simply because it already exists, is reused, or has extensive test coverage.

Prefer removing unnecessary abstractions over improving their internal implementation.

At the same time, do not remove meaningful abstractions merely to reduce the number of classes. Evaluate their actual responsibilities and benefits.

## 3. Evaluate the framework through its consumers

Treat examples as a practical evaluation of NEvo's public API and developer experience.

Investigate whether application code unnecessarily reimplements, wraps or compensates for functionality already provided by NEvo, including:

- Authorization and scoped permissions.
- Identity and IAM integration.
- Command and query handling.
- Messaging and event dispatching.
- Domain and integration events.
- Transactions and persistence.
- Idempotency and operation recovery.
- Monadic results and error handling.
- Dependency injection and module registration.
- Validation.
- Entity Framework integration.
- DDD building blocks.

If a common application requirement requires excessive boilerplate, complicated composition, manual dependency resolution or repeated workarounds, investigate whether the framework itself should be improved.

Distinguish between:

1. Incorrect usage of an existing framework capability.
2. Missing or insufficient framework capabilities.
3. Poor composition between otherwise correct framework modules.
4. Legitimate application-specific complexity.

Do not automatically move application-specific code into the framework. A new framework abstraction must address a genuine, reusable problem.

Conversely, do not leave repeated workarounds in examples merely because the framework technically supports the required behavior.

The framework should reduce accidental complexity, not require consumers to build another framework on top of it.

## 4. Dependency injection and dependency management

Review dependency management throughout examples.

Identify:

- Service Locator usage.
- Unnecessary "IServiceProvider" injection.
- Manual service resolution within business logic.
- Hidden dependencies in static helpers and extension methods.
- Delegates or factories introduced solely to conceal dependencies.
- Unnecessary service scopes.
- Incorrect dependency lifetimes.
- Excessive constructor dependencies indicating unclear responsibilities.
- Interfaces introduced without a meaningful architectural purpose.

Prefer explicit dependencies and standard dependency injection.

Infrastructure-level dynamic resolution may be justified, but it should not become a default application development pattern.

Verify that framework registration and configuration APIs allow applications to express their dependencies clearly without excessive ceremony.

## 5. Monadic programming and error handling

NEvo provides monadic abstractions to support explicit result handling and operation composition. Examples should demonstrate their intended usage.

Look for patterns such as:

- Immediate unwrapping of results using "Match(value => value, error => throw error)".
- Exceptions used as a substitute for expected business outcomes.
- Repeated "IsSome" or "IsSuccess" checks followed by equivalent matching.
- Unnecessary conversions between "Option", nullable values, sentinel values and exceptions.
- Artificial fallback values such as "Guid.Empty".
- Nested result handling that could be expressed through composition.
- Inconsistent error propagation.
- Loss of error information during transformations.
- Excessive monadic ceremony that makes straightforward code harder to understand.

Evaluate whether existing composition APIs are sufficient and ergonomic.

Expected business failures should remain explicit throughout the application flow. Conversion into HTTP responses, transport-specific errors or exceptions should happen at an appropriate boundary.

Unexpected infrastructure failures may still require exception-based handling.

Do not force monadic programming into every method. Use it where it improves correctness, expressiveness and composition.

If correct monadic usage consistently produces unreadable code, investigate the framework API rather than accepting unnecessary complexity.

## 6. Vertical Slice Architecture

Verify whether examples actually follow Vertical Slice Architecture rather than merely organizing files into feature directories.

Review:

- Cohesion of individual use cases.
- Ownership of commands, queries, handlers, validators and contracts.
- Unnecessary horizontal application layers.
- Shared services that accumulate unrelated use-case logic.
- Generic abstractions introduced prematurely.
- Cross-feature dependencies.
- Business logic hidden in common helpers.
- Excessive indirection between an endpoint and its actual behavior.
- Duplication introduced by inconsistent architectural decisions.

A use case should be understandable without navigating through numerous unrelated files and generic abstractions.

Some duplication between independent slices may be preferable to premature coupling.

Extract shared behavior when it represents a genuine shared responsibility, not simply because several lines of code look similar.

## 7. Domain-Driven Design

Review the use of DDD throughout the examples, especially Booking.

Verify that:

- Aggregates represent meaningful consistency boundaries.
- Business invariants are enforced by the domain model.
- Domain entities expose meaningful business operations rather than unrestricted state mutation.
- Value objects represent actual domain concepts.
- Strongly typed identifiers are used consistently within appropriate boundaries.
- Domain services and policies express genuine domain responsibilities.
- Application orchestration is not incorrectly placed inside the domain.
- Domain logic is not unnecessarily moved into application handlers or infrastructure services.
- Repositories have clear responsibilities and do not become generic persistence frameworks.
- Domain projects remain independent of messaging, persistence and other infrastructure concerns.
- Private domain events and public integration events remain clearly separated.
- Integration event mapping and dispatching follow the intended NEvo architecture.

Do not apply DDD mechanically to every part of the application.

Simple CRUD operations should remain simple. Rich domain models should be used where business complexity and consistency requirements justify them.

The examples should demonstrate both approaches and explain their boundaries through the implementation itself.

## 8. Authorization and security

Review authorization across all relevant application flows, not just individual permission checks.

Investigate:

- Duplicated authorization logic.
- Unnecessary wrappers around "IAuthorizer".
- Manual filtering where authorized queries should be used.
- Inconsistent permission evaluation.
- Authorization performed at the wrong architectural boundary.
- Repeated authorization checks without a clear reason.
- Authorization logic mixed with unrelated persistence or orchestration responsibilities.
- Incorrect handling of missing and inaccessible resources.
- Potential disclosure of resource existence.
- Authorization during retries, replay and idempotent operation recovery.
- Tenant and scope isolation.
- Authorization behavior when permissions change between operations.

Simplification must not weaken security.

In particular, do not remove repeated authorization checks or deferred authorization mechanisms without understanding the security guarantees they provide.

If authorization requirements are difficult to express using NEvo's public API, document the exact scenario and propose an appropriate improvement.

## 9. Persistence, transactions and idempotency

Review the interaction between application logic, persistence and operation execution.

Look for:

- Unnecessary database queries.
- Repeated entity loading.
- Manual persistence orchestration already supported by NEvo.
- Inconsistent transaction boundaries.
- Unnecessary repositories or persistence wrappers.
- Incorrect tracking and no-tracking behavior.
- Persistence concerns leaking into domain models.
- Excessive complexity introduced by idempotency.
- Application handlers compensating for missing operation lifecycle guarantees.
- Repeated recovery and retry logic.
- Hidden coupling between authorization, persistence and idempotency.
- Technical operation identifiers leaking into unrelated domain concepts.

Determine whether the application expresses business intent directly or spends most of its code managing technical execution details.

Preserve existing guarantees related to concurrency, transaction consistency, retries, recovery, authorization and operation identity.

Do not simplify a complex implementation by silently removing behavior required for correctness.

## 10. General code quality and modern .NET practices

Perform a detailed review of implementation quality.

Look for:

- Overengineered solutions to simple problems.
- Unnecessarily complex method signatures.
- Nested generics, tuples and delegates that obscure intent.
- Excessive fully qualified type names.
- Unnecessary mappings and conversions.
- Inconsistent naming conventions.
- Ambiguous method and type names.
- Methods combining unrelated responsibilities.
- Dead code and obsolete compatibility paths.
- Redundant interfaces and implementations.
- Unnecessary allocations or repeated operations.
- Inconsistent asynchronous programming.
- Incorrect cancellation token propagation.
- Magic values and sentinel values.
- Unnecessary mutable state.
- Excessive defensive programming where invariants are already guaranteed.
- Comments explaining unnecessarily complicated code instead of simplifying it.
- Legacy implementation patterns that no longer make sense with the current .NET and C# versions.

Use modern .NET and C# capabilities where they provide genuine benefits.

Do not introduce language features solely because they are available. Readability and maintainability take precedence over novelty or brevity.

## 11. Test quality

Passing tests are not sufficient evidence of good architecture or implementation quality.

Review whether tests:

- Describe meaningful behavior.
- Verify business invariants and observable outcomes.
- Follow the agreed What / When / Expected naming convention.
- Clearly separate preparation, execution and verification.
- Cover realistic scenarios and failure paths.
- Avoid excessive mocking of internal implementation details.
- Avoid unnecessary test infrastructure and abstractions.
- Remain understandable without extensive navigation.
- Verify security, concurrency and recovery guarantees where applicable.
- Allow implementation refactoring without unnecessary test changes.

Identify tests that primarily preserve existing implementation details rather than meaningful behavior.

Do not treat existing tests as proof that an abstraction is necessary.

Where appropriate, introduce characterization tests before refactoring complex behavior.

## 12. Cross-example consistency

Compare equivalent patterns across different examples and modules.

Determine whether similar problems are solved consistently, particularly in:

- Authorization.
- Command and query handling.
- Error handling.
- Dependency injection.
- Persistence.
- Domain modeling.
- Event publication.
- Validation.
- Configuration.
- Testing.

Identify historical inconsistencies resulting from different implementation periods, different agents or incremental specification changes.

Where multiple approaches exist, establish which one should be considered the recommended NEvo approach and explain why.

Do not enforce uniformity where different requirements justify different solutions.

## 13. Review the existing architectural guidance

Investigate whether the identified problems are caused by missing, ambiguous or insufficiently enforced architectural guidance.

Review existing repository instructions, architectural documentation, coding standards and agent guidance.

Determine whether they adequately define:

- Recommended framework usage.
- Vertical Slice Architecture.
- Dependency injection practices.
- Monadic composition and error handling.
- DDD boundaries.
- Authorization patterns.
- Criteria for introducing abstractions.
- Test structure and naming.
- Expectations for reference implementations.

If existing rules are sufficient but consistently ignored, investigate why current review and implementation processes fail to enforce them.

If rules are missing or ambiguous, propose concrete improvements.

Avoid creating generic architectural documentation that does not translate into actionable implementation and review criteria.

## 14. Expected audit methodology

This must be a code-level architectural review, not a superficial static analysis exercise.

Read the actual implementations, their callers, related tests, framework APIs and relevant architectural decisions.

For every significant finding:

- Identify the exact location and affected execution paths.
- Explain the current behavior.
- Explain why the implementation is problematic.
- Establish the underlying cause.
- Identify existing NEvo capabilities that may already address the problem.
- Propose a simpler or more appropriate solution.
- Explain which functional and non-functional guarantees must be preserved.
- Identify required regression tests.
- Determine whether the change belongs in examples, the framework, architectural guidance or a combination of these.

Look beyond individual files. Follow complete execution paths and identify systemic patterns.

When an unnecessary abstraction is discovered, search for similar implementations elsewhere in the repository.

Do not limit the audit to obvious bugs, compiler warnings, analyzer findings or conventional code smells.

Question architectural decisions, including decisions that were previously accepted.

## 15. Expected deliverables

Produce a comprehensive audit report containing:

- An overall assessment of the quality of the examples.
- An inventory of concrete findings with file and line references.
- Systemic architectural and implementation problems.
- Examples of unnecessary abstractions and accidental complexity.
- Cases where existing NEvo functionality is incorrectly used or unnecessarily wrapped.
- Cases where the framework's public API creates unnecessary complexity for consumers.
- Inconsistencies between examples and architectural guidance.
- Proposed solutions with representative before-and-after code where appropriate.
- Required framework improvements, if justified.
- Required improvements to architectural documentation and agent instructions.
- A prioritized implementation plan with independently verifiable tasks.

Classify findings by severity and by their underlying cause:

- Functional or security defect.
- Architectural problem.
- Incorrect framework usage.
- Framework API or integration deficiency.
- Unnecessary abstraction or complexity.
- Maintainability or readability problem.
- Inconsistent implementation pattern.
- Missing or ineffective architectural guidance.

Distinguish confirmed problems from observations that require further investigation.

Do not invent findings to satisfy a target number of issues.

## 16. Acceptance criteria

The audit is complete when:

- All projects under examples have been reviewed.
- Significant application execution paths have been traced.
- Suspicious abstractions have been evaluated based on their actual purpose.
- Existing framework capabilities have been considered before proposing additional application abstractions.
- Systemic problems have been identified rather than treated as isolated code smells.
- Framework limitations have been distinguished from incorrect framework usage.
- Proposed changes preserve business behavior and security guarantees.
- Findings are supported by concrete code evidence.
- The resulting implementation plan addresses underlying causes rather than cosmetic symptoms.

Do not start a broad refactoring before the findings and proposed architectural changes have been reviewed and accepted.

## Final principle

The goal is not to make examples look more sophisticated, introduce more design patterns, or demonstrate every capability of NEvo.

The goal is to make them simple, expressive, correct and representative of how we actually want applications built with NEvo.

Every abstraction should earn its place. Every additional layer should solve a real problem. Every framework capability should provide a tangible benefit to its
consumers.

If a straightforward business operation requires a disproportionate amount of technical code, investigate why.

If application code repeatedly compensates for the framework, improve the framework.

If the framework already solves a problem, use it rather than building another abstraction around it.

Examples should demonstrate the value of NEvo, not conceal its shortcomings behind application-specific workarounds.

## Answers in the Session

### Changes of NEvo

Yes. Changes to NEvo itself are explicitly within the scope of this Specification, subject to my approval of each proposed architectural or public API change.

However, do not assume that the current application architecture or execution flow is correct and that NEvo must simply be extended to accommodate it.

Before proposing a framework change:

- Challenge the underlying requirement and the current implementation.
- Investigate whether existing NEvo capabilities can solve the problem through better composition.
- Determine whether the problem originates in the application, the framework, or the integration between framework modules.
- Consider simplifying or redesigning the existing execution flow rather than introducing another abstraction.
- Present the proposed public API with concrete before-and-after consumer code.
- Explain compatibility implications, security guarantees, affected modules and other potential use cases.
- Demonstrate that the proposed change reduces overall complexity rather than merely moving it from examples into the framework.

Do not introduce Booking-specific concepts into NEvo or create generic abstractions around requirements that are not genuinely reusable.

For authorization and idempotency specifically, investigate the complete operation lifecycle and pipeline ordering before introducing additional authorization
APIs. The objective should be a coherent execution model, not simply making it easier to perform the same authorization checks manually in multiple places.

For HTTP error mapping, investigate whether the existing internal mechanism can become a supported, reusable public capability without duplicating
implementation or introducing unnecessary API surface.

Approved framework improvements should be implemented and consumed by the examples within this Specification. I do not want confirmed framework deficiencies to
remain as permanent application-level workarounds.

The examples should serve as practical validation of NEvo's architecture, API design and developer experience.

Prefer simplifying existing mechanisms over adding new ones.

### What is repaired

All examples should be audited and repaired within this Specification.

The expected outcome is a consistent quality standard across the entire "examples/" directory, not just an improved Booking application accompanied by a backlog
of known problems elsewhere.

Apply the following principles:

- Fix confirmed functional defects, security issues, architectural problems, unnecessary complexity and incorrect framework usage across all examples.
- Address recurring problems systematically rather than fixing individual occurrences independently.
- Preserve the educational purpose of each example. Concepts, EventSourcing, Booking and the IAM console host do not necessarily require the same architectural
  patterns.
- Keep simple examples simple. Do not introduce DDD, additional layers or abstractions where they provide no meaningful benefit.
- When a framework improvement is approved, review all examples for opportunities to adopt the improved API and remove existing workarounds.
- Remove obsolete implementations, redundant helpers and compatibility paths that are no longer necessary.
- Update relevant documentation and tests to reflect the resulting recommended usage.
- Ensure that every example remains independently understandable and runnable.

Routine corrections and refactoring within the approved architectural direction do not require individual approval. Significant architectural redesigns, public
framework API changes and substantial scope extensions must be presented for approval first.

Do not defer confirmed problems merely because they occur outside Booking. Deferral should be an explicit, justified decision rather than the default approach.

The final result should be a collection of examples that we can confidently recommend to NEvo users as reference implementations, with no known unjustified
workarounds or architectural anti-patterns.

### Tasks

`management-writes` and `reserve-again` are put on hold until the design is revised.

### Framework level

All issues should be solved on framework level, not workaround level.

## Clarifications to the first audit

Given by the owner on 2026-12-31 with the result of the first audit, in their words. The updated Specification and the initial audit are accepted in principle. The
investigation into `ReservationAccess` and `RoomManagementAccess` "correctly identifies the architectural problem rather than merely treating implementation
symptoms".

### Requirements and acceptance criteria

- R36: Preserve legitimate application orchestration. The objective is to remove unnecessary technical ceremony and duplicated framework responsibilities, not
  to move all application behavior into NEvo.
- R38 and AC42: Distinguish expected business failures from unexpected infrastructure failures, programming errors and contract violations. Do not mechanically
  force every failure or method into `Either`.
- R41: Distinguish technical operation identifiers and persistence versions from meaningful domain identifiers and domain concepts.
- R44 and AC48: Preserve behavioral scenarios and guarantees, not necessarily the existing implementation of tests. Integration tests may inspect persisted state
  when that state represents an explicit system guarantee.
- R45 and AC47: Automate architectural rules where they can be enforced reliably. Avoid brittle source-code searches, excessive architecture testing
  infrastructure and false positives.
- AC39: Demonstrate reduced accidental complexity, improved readability, correctness, consistency or developer experience. A reduction in lines of code is useful
  evidence but must not be a mandatory success criterion.
- AC41: Prohibit reimplementation and unnecessary duplication of NEvo mechanisms, not legitimate explicit usage of public APIs such as `IAuthorizer`.

### Findings requiring further investigation

- A4: Method length and dependency count are indicators, not sufficient evidence of an architectural defect. Establish the actual responsibilities and coupling.
- A7: Investigate whether the implicit mutable `CurrentOperation` contract can be replaced by an explicit, typed operation result. Do not introduce another ambient
  context merely to hide the problem.
- A8: Distinguish persistence-level optimistic concurrency from client-supplied expected-version semantics. Investigate how both should be supported by NEvo.
- A13: Do not automatically extend `IAuditedExecutor` with additional generic service parameters. Consider whether an explicitly injected operation class already
  solves the problem.
- A15: Establish whether the repeated rights queries represent genuinely reusable functionality or legitimate module-specific behavior.
- A17: Establish whether the property is an unnecessary testing accommodation or a legitimate configuration inspection capability.
- A21: Do not classify database inspection as an anti-pattern when it verifies an explicit persistence, security, audit or recovery guarantee.

### Operation execution architecture

Do not prematurely decide that a new middleware, pipeline stage, authorization API or generic idempotency framework is required. First investigate the existing
message execution model, transaction boundaries, handler-level authorization, audit, inbox, retries, recovery and error translation as a whole. Compare viable
architectural alternatives using complete execution paths and realistic consumer code. Pay particular attention to:

- Authorization before operation information can be disclosed.
- Authorization of replays after the original resource has been deleted.
- Permission revocation between the original request and replay.
- Durable operation records and their transaction boundaries.
- Concurrent execution across multiple hosts.
- Audit semantics for rejected, successful and replayed operations.
- Existing inbox capabilities and their semantic differences from user-operation idempotency.
- Explicit operation results and concurrency tokens.
- Compatibility with existing NEvo consumers.

The objective is a coherent execution model with clear responsibilities, not another layer placed around the existing pipeline.

### Developer experience validation

Add an acceptance criterion that validates the resulting public APIs through a representative new use case. Demonstrate how a consumer would implement it using
supported NEvo APIs, without copying existing Booking infrastructure or introducing application-specific framework workarounds. Evaluate the complete consumer
implementation, including configuration, authorization, command handling, persistence, error handling, idempotency where required, and tests.

### Architecture and review process

A20 is a systemic process finding and must be addressed accordingly. Existing guidance was insufficiently enforced during design, implementation and review. Future
API drafts and architectural proposals must show realistic consumer code, actual dependency types, method signatures, return types and complete representative
execution paths. Do not hide architectural complexity behind pseudocode parameters, unnamed delegates, generic helpers or omitted infrastructure. Reviewers must
challenge the necessity of abstractions and verify whether existing framework capabilities already solve the problem.

### Next step

Keep `management-writes` and `reserve-again` on hold. Complete the remaining audit coverage during the design step, including tests, configuration, scripts,
documentation, cross-service execution paths and other consumers of potentially affected framework APIs. The current findings are a good starting point, but the
framework-level causes and proposed solutions must be validated before implementation begins. No broad refactoring or framework API changes should begin before the
revised design is approved.
