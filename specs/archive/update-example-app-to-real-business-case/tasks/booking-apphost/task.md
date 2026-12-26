# Start either setup with one command

Second half of AC8: the AppHost starts the monolith or the three services, and every resource becomes healthy.

## Scope

- `NEvo.Booking.AppHost` with one launch profile per setup: `monolith` and `microservices`. The mode of the services (`claims-roles` or `local-roles`) is a setting.
- Both start SQL Server, the identity host, the test mailbox and the admin console. Each service gets its own database; the monolith has one for the business data.
- Secrets of the service clients are generated and kept in the user secrets, as today for `servicea`.
- Remove ServiceA and ServiceB from the AppHost.
- Demo data for the walkthrough: a few rooms in two hotels and the users of the roles. The data comes through the normal commands, not through the database. A script or HTTP file is enough.
- Correct `development.local-setup`: commands, resources and health addresses.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- **Start both profiles with Docker** and wait until every resource is *Running* and *Healthy*. Then run one scenario by hand in each: register a room, reserve, confirm, cancel. Record what you saw.
- Without Docker this Task cannot be finished: ask for it instead of reporting success.
