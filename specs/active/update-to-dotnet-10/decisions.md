# Decisions

## Context

NEvo is unpublished. The owner confirmed the compatibility boundary and verification scope during requirements gathering. These decisions govern the migration. Specific release numbers remain time-sensitive.

## Options

Supporting both .NET 9 and 10 would retain older consumers and require resolving and testing two dependency sets. A single target allows all projects to use the same platform. Build-only verification would miss failures in resource wiring and service startup. Combining optional rewrites with the upgrade would make regressions harder to attribute.

## Decision

- Target .NET 10 exclusively across libraries, tests, examples and CI. Earlier consumers must retarget. No compatibility layer is required.
- Use the latest stable releases within .NET 10 and the latest stable compatible Aspire. Update other dependencies only where required for compatibility. Align current documentation with the resulting environment.
- Require full solution verification and live ExampleApp startup. The live check can be recorded separately from CI.
- Propose optional C# 14 and .NET 10 simplifications for separate owner approval. Include only changes needed to complete the migration in implementation.

## Consequences

The platform break is intentional. Preserve existing behavior and modularity. A necessary source break must be explained in migration guidance. Changes to package ownership, functionality or public contracts beyond the agreed migration require owner review.

No blocking requirements remain. Exact versions, compatible SDK installation steps and the smallest necessary source adaptations are implementation details subject to the evidence in [Design & contracts](backend.md).
