# Change the default dispatch address and document upgrades

F1, R27, AC26. Characterize explicit paths and full BaseAddress first. In src/NEvo.Messaging.Web implement MessagesEndpoint.DefaultPrefix and AddressAt and the exact mapping defaults. Keep existing Booking peers communicating until the coordinated route cutover by making their current prefix explicit where necessary. Update the package reference and upgrade instructions including recompilation, coordinated deployment and transitional dual mapping.

## Acceptance

Exercise sender and receiver at /internal/messages/dispatch, custom and dual paths, mounted hosts with either trailing slash and unchanged explicit addresses in package tests.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
Run dotnet build then dotnet test synchronously at the root.
Run nevo-specflow docs check and refresh indexes with --write if needed.

Send the same message to both protected receiver paths with an inbox enabled and assert one handler execution. Cover all three upgrade cases and the protection warning in the package guide.
