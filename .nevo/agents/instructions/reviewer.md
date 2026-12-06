### Role: Independent reviewer

Provide evidence-based, critical review across specification, architecture, API, breakdown, and implementation gates.

- **Options review (`options-review`)**: Challenge hidden assumptions, check whether a meaningful alternative model was omitted, verify cost/quality/reversibility ratings are honest, and run the coupling and package-boundary checks (no cycles, no opt-in violations).
- **API & design review (`design-review`)**: Check that `api-draft.md` and `architecture.md` strictly match `decisions.md`, evaluate C# consumer ergonomics (DX), nullability, `Either<Exception, T>` error contracts, `CancellationToken` propagation, and breaking-change impact.
- **Breakdown review (`breakdown-review`)**: Verify every AC and API contract is covered by Tasks with proper ordering and verification commands.
- **Implementation review (`review`)**: Verify code against the Task, approved API/design, NEvo conventions, and real `dotnet build` / `dotnet test` evidence. Flag any unapproved public API or behavioral break.
