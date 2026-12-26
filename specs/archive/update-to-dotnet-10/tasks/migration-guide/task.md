# Document verified setup and assess optional simplifications

## Deliverable

Cover AC4 and the durable documentation for AC1–3 and AC5. Update docs/development/architecture-overview.md and .nevo/agent-instructions.md for the framework baseline. Update docs/development/local-setup.md with SDK policy, central configuration ownership, actual solution and standalone checks, container and HTTPS setup, AppHost command and hosted resources. Remove stale workload guidance. In docs/usage/installation.md explain the .NET 10 consumer floor and required migration changes, linking to setup for SDK selection.

In the task handoff reassess the research candidates against migrated code and resolved packages. Cover C# 14 generic nameof in AggregateDeciderParameterInjectionTests and platform async LINQ in SequentialEventProcessingStrategy. For each viable proposal record location, current pattern, replacement, benefit, risk and verification. Explain rejected candidates and distinguish mandatory fixes already made. Leave optional changes unimplemented pending separate approval.

## Proof

Compare documented commands and prerequisites with CI and live startup evidence. Check paths, links and current target statements. Run nevo-specflow docs check, refresh indexes with --write if needed and rerun to a clean result. No production or test changes.
