### Verification by Task type

Match verification to what the Task actually changes. The implementer runs it; a reviewer runs only what has no usable evidence:
- **`implementation` Tasks (production or test .NET code)**: run `dotnet build` and `dotnet test` synchronously and confirm a clean pass. If durable `docs/` were also updated, run `nevo-specflow docs check`.
- **`ui-screens` and `ui-implementation` Tasks and others that change `web/iam` or `src/NEvo.Iam.AdminUi`**: run the commands of the front end you changed (`development.iam-frontend` for `web/iam`). `dotnet build` and `dotnet test` at the root cover neither. Without a change of .NET code the root commands are not required.
- **`documentation` Tasks (docs-only, no `.cs`/`.csproj` changes)**: run `nevo-specflow docs check` (and `--write` if indexes need updating). Full `dotnet build` / `dotnet test` is not required unless code examples or projects changed.

### Checks that depend on time

Do not wait for real time to pass when a setting or a test clock can shorten it. To check what happens after a reservation runs out, for example, set `TimeToConfirm` to a few seconds for that run and put it back afterwards. If it cannot be shortened, say so in the result.

### Testing discipline

Load `development.testing` when writing or restructuring tests. When modifying existing subsystem behavior, add characterization tests first to capture current behavior before changing it. When reporting build or test failures, explicitly distinguish environment/tooling errors and pre-existing issues from regressions introduced by the Task.
