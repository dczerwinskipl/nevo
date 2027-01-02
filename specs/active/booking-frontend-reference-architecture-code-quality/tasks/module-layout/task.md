# Publish one way to lay out, host and connect a module

Row 1a, R40, R43, AC44, AC46. It writes down the rule the owner decided on 2027-01-01, before the next modules are rewritten. The rules are in `decisions.md`: D-18 for the layout, D-20 for the screens, the connection to the
hosts and plain data (CRUD). This Task publishes them; it does not change them. It moves no file of an example and changes no production code.

**It has to be finished before `management-pipeline` starts.** It can run at the same time as `reservation-pipeline`.

## Scope

1. **`docs/development/coding-conventions.md`.** Add the layout for the modules under `examples`: the folders, the six rules, the exception for EventSourcing, and that `src` is not covered. Add the
   border between domain and handler with its table and the three questions that find the place of a piece of code. Show one good and one bad example for each of the two parts, from real files.
2. **The questions of the review.** Add 14 and 15 from the audit ("Guidance that can be checked") behind question 13, with evidence like the others. Do not renumber: other documents and notes name the
   present numbers. Say under "Limits of automation" which part types and references can check.
3. **The instructions of the agents.** Change the ranges of questions under `.nevo/agents/instructions` for the solution designer, the implementer and the reviewer, so that each answers 14 and 15. Build the
   projections from there; never edit a generated skill.
4. **`docs/usage/domain-driven-design.md`, step 10.** Say where a domain service and a policy stand (`Domain/Services`, `Domain/Policies`, only when the module has one), what a domain service may not do, and
   why it stays inside one module. Use `MoneyTransfer` as the model and `RoomHolds` as the counterexample. Link to files where they are today; the Tasks that move them change the links.
5. **The permission `ReceiveMessages`.** The API draft is corrected. Two snippets in `docs/reference/packages/NEvo.Messaging.Web.md` still use the type without saying what it is. Define it there as in the
   draft, or say it in one sentence as `docs/usage/cross-service-messaging.md` does. Check every other snippet of F1 for a type that is not defined.
6. **A new guide, `docs/usage/application-modules.md`** (`guides.application-modules`), from D-20. It is for somebody who adds a module to an application and wants to see it on the screen. Link it from
   `docs/usage/README.md`, the DDD guide (step 1), the address convention, `development.react-code` and `development.booking-frontend`. Do not copy what those say. Four parts:
   - **Screens:** one front end for each application, called `NEvo.<System>.Ui`; what of the backend belongs where in it; why there is no `Ui/` in a module.
   - **Hosting:** the four ways of D-20 with when to use each and their complete code: the host of the modules, a web server in front of the services, a package, the development server.
   - **Connection:** the six steps in the monolith in their order, the one line for the screens and what it answers, the same module as a service, and when it is done.
   - **Plain data:** when a module is plain, the five operations with file, address and duty, one complete change from the endpoint to the table with its screen, and when plain is no longer enough.

## Not in this Task

- Moving files. `management-pipeline`, `reserve-again-command`, `booking-queries` and `example-independence` do it for their modules, and `reservation-pipeline` finishes flat.
- The correction of the refund example and of its guide, which is in `example-independence`.
- The architecture tests. They come with the modules they check.
- Any change of a host, the front end or RoomManagement. Hotels get the form of the guide in `management-pipeline` and `room-hotel-ui`. Until then the guide shows its own compiled snippet and says where
  the example will be; `reference-guides` puts the link to the final code there.
- The new name of the folder and the start of the screens with Aspire for the services: `booking-ui-name-and-start` does both. Until then the guide uses `NEvo.Booking.Ui` as the rule, says that the folder is still
  `web`, links to the files where they are, and says that Docker Compose and the development server are the ways to show the screens of the services.

## Acceptance

- A reader of the conventions can name the folder of each of these without asking: a permission, a scope, a binding, a handler, what several handlers share, a policy, a domain service, a `DbContext`, a
  migration, a mapping to an integration event, the handler of an event of another module.
- Questions 14 and 15 are tried and the answers are in the result: "no" for the present `Refunds/` in Concepts, each with its place; for 15, "yes" for `TransferMoney` with `MoneyTransfer`.
- The layout is the same, folder by folder and rule by rule, in D-18 and in the conventions.
- The snippet with `ReceiveMessages` and the C# of the new guide are compiled in a throwaway project under `.nevo/local/scratch`, against the packages of this repository.
- Every step of "Connection", and ways A, C and D of "Hosting" as well as way B with Docker Compose, are checked against the files of the monolith and of one service: `Program.cs`, `MonolithAuthorization.cs`, `BookingUi.cs`, `docker/ui.inc`, `Dockerfile`, `vite.config.ts` and the host of
  `examples/IamConsole`. A step that does not
  match the code is a finding, not a reason to change the code here.
- Tried on paper with an invented plain module, such as guests: a reader who has only the guide can name every file to add and every line to change, in the backend, the monolith and the front end.

## Verification

- `npm --prefix tools/agents run agents:build`, then `npm --prefix tools/agents run agents:check`
- `nevo-specflow docs check`, with `--write` if an index needs it
- No `dotnet test` of the repository: no code changes.
