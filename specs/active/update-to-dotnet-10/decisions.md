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

## ExampleApp advisory remediation

On 2026-12-21 the owner approved the proposed fix in decision `76884b84-270f-8f92-826b-920d18742576`. Both Aspire SQL integrations at 17.0.2 still resolve Microsoft.Bcl.Cryptography 10.0.15. The audit found [GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg) in all six ExampleApp projects.

The existing `fix-exampleapp-advisory` task may add one Microsoft.Bcl.Cryptography 10.0.16 entry in Directory.Packages.props and versionless direct PackageReference items only in AppHost and ServiceDefaults. These projects own the two Aspire SQL paths. Keep central overrides disabled and leave the four APIs and framework packages free of new direct references.

Verify the resolved version and a fresh transitive audit in all six projects. Repeat the solution build and tests, standalone restore and build, and live AppHost check. Report the unrelated OpenTelemetry advisory separately.
