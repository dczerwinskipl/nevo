# Serve the shared Booking build from the monolith

R19, AC19–22. Characterize reserved prefixes first. In Monolith, Hosting and Identity.Api implement Ui:Path, development and optional publish copy, endpoint/file/reserved-404/SPA order, config.json, headers, missing-folder diagnostics and booking callbacks per D-11. Keep Node optional and services packaging unchanged. Document both starts in local-setup and Booking README.

## Acceptance

Test temporary files, deep links, reserved paths, cache and frame headers and missing folder. Build and start without dist, then publish with it and compare files against services except config.json. Verify callback and signed-out redirects.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
Run dotnet build then dotnet test synchronously at the root.
Run nevo-specflow docs check and refresh indexes with --write if needed.
