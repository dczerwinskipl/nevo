# Enforce React Hooks lint in Booking and IAM

R17, AC8/10/15. Capture the starting test counts and existing violations first. In both web roots add only the three approved dev packages, lockfiles, configs and lint scripts per D-10. Enable every recommended-latest Hooks rule as error and ban both assertion patterns. Suppress only measured Booking debt in eslint-suppressions.json. IAM starts clean. Add both checks only to the existing web job in .github/workflows/dotnet.yml.

## Acceptance

Prove a temporary new Hooks violation fails each job command, remove it and rerun clean. Record the initial suppression inventory.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
In web/iam run npm run typecheck, npm test, npm run lint and npm run build. For shared/login changes run npm run build:login and include output. Then run dotnet test tests/NEvo.Iam.AdminUi.Tests at root.
