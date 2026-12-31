# Configure the IAM console management API at runtime

F2, R26, AC25. Pin existing /iam behaviour first. Implement AdminUiOptions.ApiBasePath, validation and config.json in src/NEvo.Iam.AdminUi. Resolve apiAddress once in web/iam/admin/shared/config.ts for http.ts. Wire IAM_API_PATH in examples/IamConsole. Update package reference, console README and IAM development guide. Leave sign-in and OAuth routes intact.

## Acceptance

Test missing option/property, invalid and trailing slashes, same files embedded and standalone with /iam and /api/iam. Check actual management requests and sign-in.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
Run dotnet build then dotnet test synchronously at the root.
In web/iam run npm run typecheck, npm test, npm run lint and npm run build. For shared/login changes run npm run build:login and include output. Then run dotnet test tests/NEvo.Iam.AdminUi.Tests at root.
Run nevo-specflow docs check and refresh indexes with --write if needed.
