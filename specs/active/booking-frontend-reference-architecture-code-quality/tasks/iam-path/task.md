# Configure the IAM console management API at runtime

F2, R26, AC25. Pin existing /iam behaviour first. Implement AdminUiOptions.ApiBasePath, validation and config.json in src/NEvo.Iam.AdminUi. Resolve apiAddress once in web/iam/admin/shared/config.ts for http.ts. Wire IAM_API_PATH in examples/IamConsole. Create docs/reference/packages/NEvo.Iam.AdminUi.md and update the console README and IAM development guide. Leave sign-in and OAuth routes intact.

## Acceptance

Test missing option/property, invalid and trailing slashes, same files embedded and standalone with /iam and /api/iam. Check actual management requests and sign-in.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
Run dotnet build then dotnet test synchronously at the root.
In web/iam run npm run typecheck, npm test, npm run lint and npm run build. For shared/login changes run npm run build:login and include output. After the web/iam build run `dotnet build examples/IamConsole/NEvo.IamConsole.Host` from the root. Then run dotnet test tests/NEvo.Iam.AdminUi.Tests at root.
Run nevo-specflow docs check and refresh indexes with --write if needed.

Run `docker build --file examples/IamConsole/Dockerfile --target admin --tag iam-console .` and `docker run --rm iam-console nginx -t` for console.conf and console.inc. Repeat nginx -t with the compose.network.yaml mounts including console.network.conf and its TLS certificate and key. Check both configurations serve the configured IAM_API_PATH including /me.
