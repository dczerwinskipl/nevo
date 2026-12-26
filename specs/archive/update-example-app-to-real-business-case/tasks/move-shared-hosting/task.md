# Move the identity host, AppHost and ServiceDefaults to examples/BookingSystem

Prepares the folder of the new system (Q6). Nothing changes in behaviour: only paths, project names and namespaces.

## Scope

| Today, in `examples/ExampleApp` | New, in `examples/BookingSystem` |
|---|---|
| `NEvo.ExampleApp.Identity.Api` | `NEvo.Booking.Identity.Api` |
| `NEvo.ExampleApp.Orchestration.AppHost` | `NEvo.Booking.AppHost` |
| `NEvo.ExampleApp.Orchestration.ServiceDefaults` | `NEvo.Booking.ServiceDefaults` |

- `ServiceA`, `ServiceB` and `Documents.Api` stay where they are and reference the new paths. The AppHost still starts the old services.
- Ids of migrations, user secrets, configuration keys, ports and client ids stay.
- **Others that use the moved files:**
  - `tests/NEvo.Iam.Identity.Tests`: project reference and namespace;
  - `examples/IamConsole`: four linked source files in the project, the `using` in `Program.cs`, and the `COPY` of the folder in the `Dockerfile`;
  - the AppHost builds the admin console with a relative path to the repository root;
  - `NEvo.sln`.
- **Tests:** create `tests/NEvo.Booking.Tests` and move `OwnProfileTests`, `PasswordMailTests`, `ExampleHostTests`, `ExampleIdentityHost` and the helpers they need. `NEvo.ExampleApp.Tests` links the helpers it still uses.
- `ExampleHostTests` keeps EF Core's error about more than twenty internal service providers and therefore must not share a process with many hosts. `NEvo.Booking.Tests` will start many. Solve this here, for example by
  ignoring that warning in this test as `ExampleIdentityHost` does, and update the explanation in `development.testing`.

## Docs

Paths and names in `packages.nevo-iam-identity`, `development.local-setup`, `development.testing`, `guides.example-app-walkthrough`, and the comment in `.github/workflows/dotnet.yml`. Steps of the workflow do not change.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- In `web/iam`: `npm ci` and `npm run build`, then `dotnet build examples/IamConsole/NEvo.IamConsole.Host`
- `docker build --file examples/IamConsole/Dockerfile --target iam .` CI builds only the target `admin` and **does not notice a broken `COPY` of the identity host**. Without Docker, report this check as not done.
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
