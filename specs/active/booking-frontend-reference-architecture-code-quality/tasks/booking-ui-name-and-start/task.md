# Give the Booking UI one name and start it in both setups

Row 12a, R43. The owner decided on 2027-01-01 that the folder of the screens is called like the projects, and that both setups of Aspire start the screens. The decision is D-20 in `decisions.md`, "One name
for the screens" and "How the screens are hosted". The screens themselves do not change.

`module-layout` has written the guide `docs/usage/application-modules.md` before, with what is true until this Task.

**It starts after the last Task that changes screens and has to be finished before `acceptance-runs`.** Other Tasks still name the folder `web`.

## Scope

1. **Rename.** `examples/BookingSystem/web` becomes `examples/BookingSystem/NEvo.Booking.Ui` with `git mv`, in a step of its own without other changes. The npm package becomes `nevo-booking-ui`, the
   lock file included. The stage `web` of the `Dockerfile` becomes `ui-build`.
2. **Every place that names the folder:** project file and `appsettings.Development.json` of the monolith, the sentence in `BookingUi.cs` and its test, `Dockerfile` and its ignore file, the job `web` in
   `.github/workflows/dotnet.yml` (only the paths of Booking), `README.md`, the documents under `docs/`, comments with a path. Search for what is left: `BookingSystem/web`, `../web/dist`,
   `nevo-booking-web`. `web/iam` stays as it is.
3. **Addresses of the services as settings of the image.** `docker/ui.inc` names `http://network:7211` to `7213`. Take them from `ROOM_MANAGEMENT_URL`, `AVAILABILITY_URL` and `RESERVATIONS_URL`. Without
   them the image works in Docker Compose as today. Keep that a stopped service does not stop the web server, and that other paths under `/api` and `/internal` are 404.
4. **Aspire.** The setup `microservices` starts the resource `Ui` from the target `ui` at port 7209, as `AdminConsole` is started. The setup `monolith` does not: its host serves the same files at 7210.
   `npm run dev` uses 7209 too: say in the documents that the resource `Ui` is stopped first.
5. **Documents.** In `docs/usage/application-modules.md` correct the part "Hosting": the folder has its new name, and Aspire starts the screens of the services. Then `development.local-setup`, `development.booking-frontend`, the README of Booking.
   Name one way to start each setup, in the same words everywhere.

## Not in this Task

- Changes of screens, of addresses of the API or of ports. Embedding the files of Booking in an assembly (D-11 rejects it).
- Screens for EventSourcing and Concepts. They have none on purpose; the guide says so.

## Acceptance

- Signing in, a list, a change and a reload at the address of a panel work in all of these, from the same source: the monolith with Aspire, the published monolith, the services with Aspire, the
  services with Docker Compose. Write down the result of each.
- In the services with Aspire, one service is stopped and started again: the screens stay there, and its answers come back without a restart of the web server.
- `/internal/…`, `/api/iam`, `/api/swagger` and an unknown path under `/api` are 404 at the web server, as before.
- The monolith without built files starts, and its sentence names the new folder.
- No old name is left outside `specs/`.
- If a snippet of D-20 has to differ from what works, the result says so, and the guide shows what works.

## Verification

- In `examples/BookingSystem/NEvo.Booking.Ui`: `npm ci`, `npm run typecheck`, `npm test`, `npm run lint`, `npm run build`
- `dotnet build`, then `dotnet test`, in the root
- `docker build --file examples/BookingSystem/Dockerfile --target ui --tag booking-ui .` and `docker run --rm booking-ui nginx -t`, without the settings and with them
- `dotnet publish` of the monolith after a build of the screens, started from the published folder
- `nevo-specflow docs check`, with `--write` if an index needs it
- Stop every container and host you started.

This replaces the draft `booking-ui-hosting`, which lacked the dependency on `module-layout` and could not be edited in this step. Nothing else of its scope changed.
