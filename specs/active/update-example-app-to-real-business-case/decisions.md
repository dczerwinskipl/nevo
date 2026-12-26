# Decisions

**Status:** approved by the owner at the architecture gate. The answers were given in the Session on 2026-12-25. The full wording of D1 to D17 is in the
[overview](overview.md#owner-decisions-2026-12-25); this document gives the basis, the price and the place of each input.

## Context

The example becomes a hotel booking system whose modules run in one monolith or as microservices with the same business logic. The main question was how the modules
talk to each other, because a direct call behaves differently after a split when something fails.

## Options considered

| Model | Result | Reason |
|---|---|---|
| **E** Direct command, events through the outbox | **Chosen** | No hold, no reservation; the monolith stays simple; the cost of a split is visible |
| **C** Everything between hosts through the outbox | Rejected | A reservation would exist before the room is held |
| **A** Outbox in the monolith as well | Rejected | Hides the difference between the hosts and gives the monolith parts it does not need |
| **B** Direct command, always its own transaction | Rejected | The monolith gets the leftovers of a split. May come later as a single case |

[Solution options](solution-options.md) has the comparison and the test results.

## Approved decision & basis

Quotes of the owner are translated from Polish where needed.

| Subject | Decision | Basis |
|---|---|---|
| Scope, modules, framework, repository layout, API only | D1 to D6 | Answers in the requirements step |
| Communication between modules | Model E (D7) | "In the monolith failure means we roll everything back"; outbox "rather for events"; without a hold there should be no reservation |
| Repair after a failure | `try/catch` and a maximum time (D7) | "Keep it simple for now" |
| Outbox | Repair today's table (D8) | One table and no known defect left |
| Time to confirm | 15 minutes, configurable (D8) | Owner's choice |
| Changed period not confirmed in time | The reservation keeps its old period (D9) | A guest with a confirmed room must not lose it |
| Setups | Full monolith and full microservices only (D10) | The owner sees no sense in a monolith with only Availability outside |
| Roles and audit | Scoped by hotel, with audit (D11) | Shows permissions on data |
| Last day | Free, for departure and maintenance (D12) | One rule for both |
| Source of roles | Embedded IAM in the monolith, identity host for the services (D13) | Shows both ways |
| F6: local and remote receivers of one event | Repaired, tested in the framework (D14) | Small addition to the repaired outbox; useful for a gradual split |
| Misspelled namespace `NEvo.Messaging.Attribues` | Corrected at once, the old name is not kept (D15). Answered in the API step, after the gate | The attribute becomes part of normal use, and applications have to migrate anyway |
| Changed period that shares a day with the old one | Refused, the rule stays (D16). Decided during implementation, against the recommendation | One rule without an exception |
| Ended proposal in the overdue list | New operation "withdraw the change" (D17). Answered in the API step, attempt 3 | Without it only cancelling the whole reservation or another proposal removes the entry |

## Accepted trade-offs & deferred decisions

**Accepted**

- Every application with an outbox needs a migration. With the SQL Server layout of the guide it must also correct its own mapping.
- An application that uses the partition key attributes must change one `using`.
- In microservices there are no new reservations while Availability is down.
- After a crash a room can be blocked for up to 15 minutes. If both answers to a confirmation are lost, it is blocked until reception acts.
- The two kinds of hosts do not behave the same in a failure.
- A stay cannot be extended, shortened or shifted by a few days as a change. Reception cancels and reserves again, and can lose the room in between (D16).
- Reservations and Availability know each other: one sends commands, the other handles events. Contracts projects reference no other module.

**Later, not in this Specification**

- A saga: the same business logic, plus a component that finishes or undoes a process.
- A forced separate transaction in the monolith.
- Event sourcing, room types, rates, payments and check-in.

**Accepted with the approval, without a separate answer**

- The requirements R12 to R14, the acceptance criteria AC10, AC11 and AC13, and the domain rules without a decision number.
- Q4 (one query between modules is shown) and Q6 (the identity host moves with the new system).

**Approved by the owner on 2026-12-25 (C1):** the public API in `api-draft.md`, with the outbox worker in `NEvo.Messaging.EntityFramework` (Q8), the changes for existing applications and the
stricter AC3. The answer to the decision request was "Its ok". The request said that the findings F32 to F35 are corrected in the draft or in the Tasks; they are in the draft. F36 added later how an error of the token endpoint is told apart, without a new public type.

**Decided by the owner on 2026-12-26**, after all 23 Tasks were finished: the open notes become about four new Tasks, and finished Tasks stay closed.

| Topic | Decision | Task |
|---|---|---|
| Transient database errors | The application or the registration for its database says which errors of SQL Server and SQLite are transient. No reference to a provider in the framework. The form of the API is number 5 of the API draft. The owner approved both parts on 2026-12-26: the method `TreatAsTransient`, and looking through the plain `InvalidOperationException` that EF Core wraps around such an error | `outbox-failure-handling` |
| Lost leases, reason in `LastError` | Corrected with it | `outbox-failure-handling` |
| Tokens between services | A token is kept until shortly before it expires. A token without an issuer gives 401 | `service-tokens` |
| A version conflict of an event in the monolith | A refusal, not a 500 | `monolith-event-conflicts` |
| Tests that fail under load, missing entries in the API draft | Tests: shown and corrected where needed. The entries are in the draft; the Task compares the list with the code | `tests-under-load` |

## Consequences

**For `architecture.md`:** hold ids, `PeriodGivenUp`, the second try and the list for reception; one host per module; where permissions are checked (F13).

**For `api-draft.md`:** the repaired table and its migration; an outbox without the new delivery keeps today's behaviour; F6 and F7; queries over REST; refusals.

### Where each input is

| Input | Place |
|---|---|
| Owner: same logic, different behaviour in a failure | D7, R15, "The central problem" |
| Owner: outbox and inbox for events, synchronous calls between services, no hold means no reservation | D7, Model E, AC12 |
| Owner: show the problems of microservices and why to start with a monolith | D7, AC8, test table in the solution options |
| Owner: `try/catch` and a maximum time; saga and separate transaction later | D7, "What comes later" |
| Owner: repair the outbox; 15 minutes | D8, C2, "Choices for the outbox" 4 |
| Owner: changed period, setups, roles and audit, last day, source of roles, F6 | D9 to D14 |
| Owner: correct the misspelled namespace | D15, change table in the API draft |
| Review findings F1 to F14 | Verified by the reviewer in earlier attempts |
| Review F15: releasing by reservation id | "Every hold has its own id" in Model E, AC16 |
| Review F16: a firm claim never ends | R15, AC17, risk 3 |
| Review F17: outbox without delivery registration | "Choices for the outbox" 3 and 4 |
| Review F18: both modules know each other | "Between the modules" in the architecture |
| Review F19: leftovers in the comparison | "Differentiating trade-offs" in the solution options |
| Review F20, F21: errors of events, one bad event stops a receiver | "What an endpoint answers" and "How the caller reads an answer" in the API draft |
| Review F22 to F24: key in the guide's layout, storage without the worker, waiting rows | "DI registration" and "Compatibility" in the API draft |
| Review F25 to F29: own store, operator, transaction, `Option`, second call | API draft |
| Review F30, F31: worker without a database, clocks, Contracts | Architecture |
| Review F32 to F35: errors of the resilience handler, the time limit, a third host that is down, a missing type | "How the caller reads an answer", "What an endpoint answers" and "Package placement" in the API draft; "Time limit" in the architecture |
| Decision request about the changed period | The owner decided option 1 on the request; carried out as D9, AC16 and "A changed period is a proposal" in Model E |
| Decision request: may a changed period overlap the period the reservation already holds? | The owner decided option 2, keep the rule; D16, carried out in rule 1 of "Rules that always hold" in the architecture and in the Tasks `booking-reservations` and `booking-walkthrough` |
| Note: an ended proposal stays in the overdue list | D17; "Operations of Reservations" in the architecture and a note on the Task `booking-reservations` |
| Review F36 to F38: errors of the token endpoint, what every host needs, codes of refusals | "How the caller reads an answer" in the API draft; "Projects" and "One place translates refusals" in the architecture; notes on the Tasks concerned |
| Review F39: overlapping operations on one reservation | Rule 7, "Overlapping operations" and the table of codes in the architecture; notes on the Tasks concerned |
| Review F41: a version conflict when holding a room says `room.changed-meanwhile` | "Losing a race is a refusal" and the table of codes in the architecture; notes on the Tasks concerned |
| Review F40: duration of getting a token | "Time limit" and the failure table in the architecture; "Cancellation" in the API draft |
| Note: `PersistentStepExecutor` does not record a failed orchestration | "Known issues to update" in the overview, done by the Task `correct-known-issues` |
| Note: outdated known issue about `AggregateEvolver` | The same |

The review findings F1 to F19 are not the findings F1 to F14 of the overview; both lists use the letter F.
