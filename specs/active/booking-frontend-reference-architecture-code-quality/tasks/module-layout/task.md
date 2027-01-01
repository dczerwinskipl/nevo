# Make one module layout the rule for every example

Row 1a, R40, R43, AC44, AC46. It writes down the rule the owner decided on 2027-01-01, before the next modules are rewritten. The rule itself is in `decisions.md`, D-18. This Task publishes it; it does not
change it. It moves no file of an example and changes no production code.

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

## Not in this Task

- Moving files. `management-pipeline`, `reserve-again-command`, `booking-queries` and `example-independence` do it for their modules, and `reservation-pipeline` finishes flat.
- The correction of the refund example and of its guide, which is in `example-independence`.
- The architecture tests. They come with the modules they check.

## Acceptance

- A reader of the conventions can name the folder of each of these without asking: a permission, a scope, a binding, a handler, what several handlers share, a policy, a domain service, a `DbContext`, a
  migration, a mapping to an integration event, the handler of an event of another module.
- Questions 14 and 15 are tried and the answers are in the result: "no" for the present `Refunds/` in Concepts, each with its place; for 15, "yes" for `TransferMoney` with `MoneyTransfer`.
- The layout is the same, folder by folder and rule by rule, in D-18 and in the conventions.
- The snippet with `ReceiveMessages` is compiled in a throwaway project under `.nevo/local/scratch`, against the packages of this repository.

## Verification

- `npm --prefix tools/agents run agents:build`, then `npm --prefix tools/agents run agents:check`
- `nevo-specflow docs check`, with `--write` if an index needs it
- No `dotnet test` of the repository: no code changes.
