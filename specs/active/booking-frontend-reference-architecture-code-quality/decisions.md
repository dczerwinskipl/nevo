# Decisions

The non-obvious choices of the design, with what was given up. "Owner" marks what the owner approves by confirming this step. The designs are in
[Design & contracts](backend.md), [Front-end architecture](architecture.md) and [Public API draft](api-draft.md).

## Summary

| Id | Decision | Answers | Approval |
|---|---|---|---|
| D-1 | The record of operations is a table of each module, written by a small runner at the endpoint; it belongs to the example | Q1 | Owner: two new example projects, persistence. **Open again** since the [audit](audit.md) |
| D-2 | Version and identity are fields of the command | Q2 | – |
| D-3 | The version is a random value in the entity, not a counter | Q2 | Owner: migration |
| D-4 | The identity is a UUID version 7, so its age is known without a record | Q1 | – |
| D-5 | Reservations derives the hold id from the full operation key | Q9 | – |
| D-6 | A lost race in Availability is "try again", not a conflict of the reservation | Q1 | Owner: changes an answer |
| D-7 | No read endpoint for the result, and no list of allowed actions | Q1, Q3 | – |
| D-8 | One store above the pages for what belongs to the open step | Q4 | – |
| D-9 | One owner of the panel above the pages | Q5 | – |
| D-10 | All React Hooks rules, strict from the first day, with a list that shrinks | Q6 | – |
| D-11 | The monolith serves files from a folder; publishing takes `web/dist` along when it is there | Q7 | – |
| D-12 | The scenarios for both deployments are written down and run by hand | Q8 | – |

## D-1: Record of operations

**Open again** (R36, R47). The owner rejected the runner at the endpoint after they had seen its code. The needs it answers and the results of the trial below stay valid. The reasons in the
table of rejected ways are examined anew, the inbox and the pipeline first. The revised design replaces this section.

**Chosen.** Before the work, the operation is accepted: a row with user, identity and fingerprint is committed on its own. The work runs in one transaction that first
locks this row, then dispatches the command, then marks the row as done. A refusal is written after the rollback.

**Tried** with a throwaway copy of the example, on SQL Server with and without `READ_COMMITTED_SNAPSHOT`, and on SQLite:

| Tried | Result |
|---|---|
| Six identical requests at the same moment | one change; all six answered "done", five of them as replays |
| Six identical requests that a rule refuses | all six get the same refusal; nothing changed |
| A failure after the work began, then the same identity with other contents | refused, although the work was rolled back |
| The same operation again after that failure | done once |
| The database connection of a running operation is cut, as when its host stops; the same operation already waits at a second host | the first try left nothing; the second host did the work once; a further repetition was a replay |
| Eight identical requests at two hosts with one database | one change |
| An `[Audited]` command that joins the outer transaction | the same audit records as today, for success and refusal; a replay writes none |

**Not tried:** the services deployment, where a stopped host can leave a hold in Availability, and the removal of old records. Both are in the [verification](backend.md#verification).

| Rejected | Why |
|---|---|
| Inbox of NEvo | Knows only the id of a message: no contents, no user, no refusal. It is written with the work, so nothing remains after a rollback. The monolith has none |
| One row, written only together with the work | After a rollback nobody knows any more what the identity stood for (N2) |
| A lease with an end time instead of the lock | Needs a time that is right for every operation, and a second host could begin while the first still works |
| Two middlewares in the message pipeline | The retry and the transaction are in between, the refusal must be written after both; it would be a framework feature by its nature |
| A package of NEvo | One example is not enough to know its form. The runner is small and separate, so it can become one later. That would be another Specification |
| One table for all modules | A module would write data of another one |

**Cost.** Each change of a user has one short transaction more, a refused one two. The table has one row for each change of the last seven days.

**Two new projects**, because a module must not reach ASP.NET Core (`ModuleReferenceTests`): `NEvo.Booking.Operations` and `NEvo.Booking.Operations.Api`. Copying the code into both modules was the alternative. About 200
lines with the most difficult rules of this change would then exist twice.

## D-2: Fields instead of headers

`ETag` and `If-Match` are the usual way in HTTP. Here they fit badly: the answer for an outdated version would be 412 while the owner confirmed one conflict answer with 409; versions come in
lists, where a header cannot say them; and "Reserve again" names two reservations. As fields, version and identity are in the contract that Swagger shows, and a command says itself what it needs. NEvo needs no change.

## D-3: Random value instead of a counter

Today `int Version` starts at 0 for a hotel that is added again, which breaks AC3. `rowversion` of SQL Server would change by itself, but SQLite, which most tests use, does not have it, and the value is known only after the write. A
new `Guid` at each real change is known before the commit, so the record can say which version the operation made. EF checks it in the same statement as before.

The migration replaces the column. Existing rows get a value of their own. Going back is possible, with every version at 0. The databases of the example are made anew by the demo.

## D-4: Age from the identity

The backend must tell an old identity whose record is gone from a new one. Alternatives were a time in a second field, which a caller could change on a retry, and keeping the identities for ever. A UUID version 7 has its time inside.

- Too old is 7 days after the time in it. More than one day in the future is refused as malformed: it would outlive its record.
- The time comes from the caller and is not trusted for anything else. A caller who writes a wrong one harms only themselves: the identity is refused, or the version refuses the work.
- A record is removed when both the identity and the acceptance are older than 7 days, plus one hour. So an identity is always refused before its record goes, as N2 asks.

## D-5: Derive the hold id from the full operation key

Availability identifies a hold globally by `HoldId`. Two users may send the same public `OperationId` (T11). Using that UUID directly would let the second request claim success on the first user's hold even for different days. Confirmation or release could then affect the wrong reservation.

For Reserve, Change period and Reserve again, Reservations derives a stable internal `HoldId` from the same key as the operation record, including caller kind, caller id and `OperationId`. Use a simple internal function with an unambiguous deterministic encoding as described in [the backend design](backend.md#hold-identity). The public UUID, operation table and Availability messages stay unchanged.

A fresh id on every attempt would make a valid hold left by a failed attempt block its own retry. With a stable id, `Room.Hold` recognises that operation's valid hold and replaces an expired one. A different user gets a separate id even with the same UUID.

The clean-up of a first try that arrives late could release the hold of the second one. The reservation then exists without a hold, the confirmation is refused as `hold.expired`, and the
user reserves again. This needs a clean-up that overtakes its own repetition by seconds, and it ends in a state that exists today anyway.

## D-6: Two meanings of a lost race

`concurrency-conflict` is returned today in two cases: somebody changed **this reservation**, or somebody else reserved **the same room** at the same moment, so that Availability could not save. In the second case the user has the present version and nothing about their
reservation has changed. Refusing it for good would make them look for a change that does not exist.

- Only the entity of the operation itself gives `concurrency-conflict`.
- A lost race anywhere else certainly had no effect. It is "failed for now": 503 with `operation.try-again`, and the same operation can be sent again.

The SQL Server tests of these two races (`Operation_WhoseEventLosesARace…`, `ExactlyOneIsConfirmedAsync`) expect the old answer and change, with N2 as the reason. For the user the message is the present one for an action that did not succeed, instead of "somebody changed it".

## D-7: No additional endpoints or lists

Sending the operation again tells its result and does nothing twice, so a read adds nothing. A list of allowed actions in each answer would be out of date when a countdown ends, and the browser would compute it anyway.

## D-8: One store instead of three mechanisms

Today what belongs to an open step is kept in components, in refs, in contexts of a page, in the navigation state and in receivers found by name, because a panel is built again when the layout changes. The approved drafts add a sixth place. One store above the
pages, whose entries live as long as the address asks for the step, replaces them.

| Rejected | Why |
|---|---|
| A library for state or forms | A new package, and it does not know when an address leaves a step |
| Reducer in each hook, and `sessionStorage` beside it | Keeps the receivers and adds a synchronisation |
| TanStack Query mutations with persistence | Its mutations are repeated by the library. Here nothing may be sent by itself |
| A generic operation with callbacks for each answer | This would be the framework that R9 excludes. `useOperation` returns the answer, and each operation says in its own code what it means |

## D-9: One owner of the panel

Panels are opened and closed by the page of the list today. Two pages overlap for a moment when the place changes, and the old one closes the panel of the new one. A single owner above the pages has no such moment. With it a stay opens from a room without loading the document again, in the tests at three widths. In
a real browser this is still to be checked.

## D-10: Lint from the first day

Repairing 35 violations before the code is divided would be work twice. Switching the rules on at the end would let new ones in. The file with suppressions of ESLint keeps old ones visible and stops new ones.

## D-11: Files next to the host

| Rejected | Why |
|---|---|
| Embedding the files in an assembly, as `NEvo.Iam.AdminUi` does | That package is published. Here it would need the files at every build of the host |
| Calling npm from the project file | The .NET build must not need Node |
| Copying the files into the repository | Generated code to review in each change |

## D-12: Scenarios by hand

A browser tool would be a new package, a new CI step and several minutes for each change, for one example. The rules that can break are tested below it: host tests for the files, addresses and answers, UI tests for the screens. What remains is whether both fit together, and that is run
when a deployment changes. The scenarios are written down so that a person or an agent does the same each time.

## Consequences

- Every caller of a changed endpoint sends an identity and, for an existing entity, the version. The demo script gets a small helper.
- `operation.*` are new codes. They are documented once, for both modules.
- Two migrations, one for each module.
- F1 changes a default that is compiled into callers: an application gets it with its next build.

## Follow-up ideas, not part of this Specification

- The record of operations as a package of NEvo, when a second application needs it.
- The controlled secondary stack in [Nevo UI](nevo-ui-proposal.md).
