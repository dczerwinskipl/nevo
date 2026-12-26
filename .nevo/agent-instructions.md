# NEvo — Agent bootstrap (Nevo SpecFlow)

NEvo is a modular .NET 10 framework. AI-assisted specifications, tasks, and documentation discovery are driven externally by `nevo-specflow`.

## Agent profiles

Canonical agent profiles are defined under `.nevo/agents/definitions/` and their instruction fragments under `.nevo/agents/instructions/`. Provider-specific skills under `.claude/skills/` and `.agents/skills/` are generated projections and are not sources of truth.

A profile declares which selection modes it supports (`explicit` and/or `automatic`). Once a profile is active for an invocation, do not switch profiles mid-invocation merely because later wording resembles another profile. Deterministic workflow steps always bind a profile explicitly.

## Documentation discovery (`nevo-specflow docs`)

When the selected profile declares `knowledge.required`, load those exact stable document IDs first:

```bash
nevo-specflow docs get --content <id...>
```

When repository rules may affect the work beyond that required baseline, query the documentation index with relevant terms:

```bash
nevo-specflow docs find messaging transactions testing
```

Use `nevo-specflow docs search "<question>"` for natural-language questions when you do not know the exact repository vocabulary. Load whole documents with `nevo-specflow docs get --content <id>` or targeted sections with `nevo-specflow docs get --content <id>#<sectionId>`.

`nevo-specflow docs get` fails closed for `deprecated` and `superseded` documents. Do not infer repository-specific rules when no matching documentation exists; prefer the authoritative document over duplicated guidance.

## Build and test verification (.NET)

```bash
dotnet build
dotnet test
```

## Build and test verification (front end)

`NEvo.sln` does not build `web/iam`, `src/NEvo.Iam.AdminUi` or `examples/IamConsole`. After a change there, run in `web/iam`:

```bash
npm run typecheck
npm test                # also the allowed dependencies between features
npm run build
npm run build:login     # after a change of login or shared; commit the output
```

Then `dotnet test tests/NEvo.Iam.AdminUi.Tests` from the root. The conventions of this code are in `development.iam-frontend`: read it before you add or
move anything there.

## Owner approval boundaries

Agents may recommend architectural changes, but may **never** approve them. Owner approval is required before implementing changes affecting:
- Public API shape or breaking behavior changes
- Package dependency direction or new external NuGet dependencies
- Transaction semantics or persistence ownership
- Message processing behavior or opt-in modularity guarantees
- New packages/projects or CI/CD pipeline changes

## Temporary local agent projection tooling

Until agent profile compilation is shipped in `@nevo/specflow` (`dczerwinskipl/nevo-specflow#299`), rebuild/check generated skills after editing `.nevo/agents/` with:

```bash
npm --prefix tools/agents run agents:build
npm --prefix tools/agents run agents:check
```
