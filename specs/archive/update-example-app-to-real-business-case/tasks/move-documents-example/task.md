# Move the event sourcing example to examples/EventSourcing

`Documents.Api` becomes an example of its own (D5, R10). Its behaviour, routes, permission and modes do not change.

## Scope

- `examples/ExampleApp/NEvo.ExampleApp.Documents.Api` moves to `examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api`, with its `WALKTHROUGH.md`. The specification fixes the folder and the name of the test
  project; the project name follows from the latter.
- It references `ServiceDefaults` from `examples/BookingSystem`.
- `DocumentsApprovalTests` moves to the new project `tests/NEvo.EventSourcingExample.Tests`, unchanged apart from names and paths. Helpers that both test projects need are linked, not copied.
- `NEvo.sln`.

## Docs

New path in `development.event-sourcing`, `guides.event-sourcing`, `guides.queries`, `packages.nevo-ddd-eventsourcing`, `guides.example-app-walkthrough`, `development.local-setup` and `development.testing`.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- A search for `ExampleApp.Documents` finds nothing outside `specs/`
- Start it with the profile `local-roles` and run the first steps of its `WALKTHROUGH.md`
