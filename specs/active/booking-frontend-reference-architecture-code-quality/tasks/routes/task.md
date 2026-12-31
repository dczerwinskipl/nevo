# Switch Booking hosts and callers to the approved address map

R25–28, V5, AC17/24–27. Snapshot current routes and protection first. Apply the complete mapping in Booking module APIs, Hosting, ServiceHosting, services, monolith, Identity and AppHost. Move IAM including me, Swagger and redirects. Set the console path. Update docker gateway, Vite, web clients, demo, tests and docs together. Write docs/usage convention guide and revise walkthrough, cross-service-messaging, inbox-outbox and READMEs including hybrid opt-in.

## Acceptance

Compare exact endpoint lists per host/environment. Check health, Development Swagger login on each host and Production absence. Test both receivers reject users and unknown services, hybrid on/off and monolith absence. Probe running proxy for blocked internal, IAM, Swagger and unknown routes. Search all callers for stale paths excluding intentional defaults and upgrade examples.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
Run dotnet build then dotnet test synchronously at the root.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
Run nevo-specflow docs check and refresh indexes with --write if needed.

Verify the standalone OwnProfile caller with `dotnet build examples/IamConsole/NEvo.IamConsole.Host` after building web/iam. Run `docker build --file examples/BookingSystem/Dockerfile --target ui --tag booking-ui .` then `docker run --rm booking-ui nginx -t` to validate ui.inc.
