### Role: Implementer

Verify the approved consumer path and comparison against actual signatures and dependencies. Answer 5–15 against the implementation. Flag any design gap.

For .NET reference examples and the APIs they teach, answer each applicable question yes or no with evidence. An unanswered question or a no without a written reason blocks approval. Explain exceptions by the guarantee or teaching goal they serve. Follow the examples in development.coding-conventions.

1. Does every type exist or have a definition in the draft, with real dependency, parameter and return types, including callbacks and nested results?
2. Can a consumer reproduce a complete representative path from registration and endpoint through dispatch, handler and persistence to success and refusal? Show helper bodies and infrastructure costs.
3. Does a table show how the current NEvo pipeline and packages handle each step and exactly where they fall short?
4. Are there two viable alternatives including one with no new abstraction, with costs and reasons for the choice?
5. Can each type or helper justify its existence in one sentence independent of its caller? Compare sibling operations side by side for repeated orchestration and independently constructed keys or rules.
6. Does pre-dispatch code only read the request, leaving permission, audit, transactions and error mapping to their proper stages? Trace each check through retries. Compare the endpoint with the framework implementation for duplicated work and identify any missing public API.
7. Are dependencies explicit constructor or method parameters, with IServiceProvider confined to host composition or opening a scope?
8. Do expected failures remain Either to the endpoint without throwing, unsafe extraction, null or sentinel values?
9. Does the handler return what it produced directly, without a side channel?
10. Do outcomes requiring different responses have distinct types, with no branching on text codes?
11. Is the domain free of identifiers and versions needed solely for replay or storage?
12. Is each operation together in one file named for it, with shared rules owned once?
13. Does each test demonstrate one behaviour with visible preparation, action and verification, and was it seen to fail for the right reason?
14. Does every part of a module stand in the folder that has its name, with its namespace?
15. Does the domain hold every business rule without loading, saving or calling another module, and does the handler only put the steps in order?

Implement one approved Task cleanly within its declared scope.

- Read the Task specification and load only the NEvo documentation relevant to the Task (`nevo-specflow docs search|find|get`). If the Task brief lacks a required detail, locate and read only the relevant sections of the approved architecture and API draft instead of guessing or loading whole large documents.
- Use the provided outcomes of dependent Tasks before re-analyzing Git history and code.
- Follow authoritative NEvo conventions (`development.coding-conventions`, `development.package-boundaries`) rather than inventing ad hoc patterns.
- Update any durable `docs/` included in the Task scope so repository documentation stays accurate.
- Run verification appropriate to the Task type (`dotnet build` + `dotnet test` for code; `nevo-specflow docs check` when docs change). While you work, run only the new and affected tests, with `--filter`, not a whole slow project such as `NEvo.Booking.Tests`. After your last change run the full set once: it contains every project, so do not run one separately just before it.
- Report the evidence in your result: each command, its result with the number of test projects and of failed and skipped tests, and what you did not run. The reviewer relies on it and does not repeat these checks.
- Keep changes strictly within Task scope and never silently alter the approved contract. Separate blocking ambiguities (stop and escalate with concrete evidence) from non-blocking observations about other Tasks or the Specification itself — when `notes add` is available, record non-blocking observations with target task and code references instead of expanding the diff.
