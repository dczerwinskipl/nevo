# Behaviour

What a user and a caller of the API can notice. The words Version, Conflict, Lost answer and Replay are explained in the [overview](overview.md#context).
Addresses and codes are in [Design & contracts](backend.md). What is not named here stays as accepted in the archived Specification
`ui-for-booking-system-example`.

The rules [N1 to N10](#agreed-rules) say in detail what the requirements mean. Other sections name them by their id.

## Scenarios

### S1 Changing something that somebody else changed

| Step | What happens |
|---|---|
| 1 | Users A and B open the same room. Both see its present version. |
| 2 | B saves another capacity. |
| 3 | A types a name and saves. The request carries the version A has seen. |
| 4 | The backend refuses it as a conflict. Nothing is written. |
| 5 | The name A typed stays in the field. The panel reads the room again and shows the present name and capacity next to what was typed. |
| 6 | A saves again, which carries the version shown now, or drops the draft. Until A presses, nothing is sent. |

The same holds for taking a room out of use, renaming and deleting a hotel. These have no draft except the name; the user confirms the deletion or the
taking out of use anew.

For a reservation the panel shows its present state and offers only what is possible now. After a conflict the user presses the action again if they still
want it.

### S2 The answer is lost

| Step | What happens |
|---|---|
| 1 | User A confirms a reservation. The backend does it, but the answer does not arrive. |
| 2 | The UI says that it does not know the result and offers to try again, as today. |
| 3 | Meanwhile user B proposes new dates. |
| 4 | A presses "Try again". The UI sends **the same operation** again, with the same identity and the same old version. |
| 5 | The backend recognises the replay. It does nothing and answers that the operation was done. |
| 6 | The UI reads the reservation and shows the present state, with the proposal of B. It says that the confirmation was done and that the reservation was changed since (N4). It shows no failure. |

If the first request had **no** effect, step 4 is carried out like a first request: it is done, or it is a conflict because B changed the reservation.

### S3 The page is reloaded after a lost answer

| Step | What happens |
|---|---|
| 1 | As S2, steps 1 to 3, but A reloads the page. |
| 2 | Nothing is sent again by itself. |
| 3 | The UI shows the present state of the reservation and says that the result of the earlier confirmation is not known. It does **not** conclude the result from the present state. |
| 4 | A presses "Try again". The same operation is sent, with the same identity, contents and version. The backend answers from its record: done earlier. |

The present state cannot answer the question. A reservation that is waiting may never have been confirmed, or it may have been confirmed and then changed.
A confirmed one may have been confirmed by a colleague. The details are in N3.

### S4 Reserve again

| Step | What happens |
|---|---|
| 1 | The time to confirm has passed. Reception presses "Reserve again". |
| 2 | The UI sends one command with the former reservation, its version and the id for the new one. |
| 3 | The backend holds the room for the new reservation, makes it, and cancels the former one. |
| 4 | The UI opens the new reservation, which has a new time to confirm. |

- The room is not free, or Availability does not answer: nothing changes. The former reservation stays as it was, and the message is the present one.
- The answer is lost, with or without a reload: as S2 and S3. "Try again" sends the same operation, with the same id for the new reservation. There is
  never a second new one.
- Nobody sees one of the two changes without the other. What Availability holds after each failure is in
  [the failure table](backend.md#reserve-again-when-something-fails).

### S5 New dates while the reservation changes

The user has chosen days in "Change dates", and somebody changes the reservation. The step stays open in every case, and the chosen days stay in it.

| Now | The step |
|---|---|
| New dates are possible | Shows the changed reservation, checks the days again against the present rules and free nights, and marks what does not fit any more. It sends only after the user confirms again. |
| New dates are not possible at the moment, for example because a colleague's proposal waits | Shows the present state with the proposal, and says why the days cannot be sent now. When that ends, it goes on as in the row above. |
| New dates are no longer possible, for example because the reservation was cancelled | Shows the present state and says why. The days stay readable until the user leaves the step. |

The details are in N6.

### S6 A room that was added already

| Step | What happens |
|---|---|
| 1 | The user adds a room "Oak" for 2. The answer is lost. The room was made. |
| 2 | The user changes the draft to "Oak" for 4 and presses "Add room" again. |
| 3 | The contents differ, so this is a new operation, not a replay. The backend answers that the room exists already. **Nothing is changed.** |
| 4 | The UI opens the added room, shows its stored values (Oak, 2) and keeps the typed ones (Oak, 4) as an unsaved draft. |
| 5 | Only "Save changes" changes the room, with the version of the room shown. |

With unchanged contents, step 2 is a replay: it is answered as done and the added room is opened.

## Rules

### B1 What carries a version

| User operation | Version of |
|---|---|
| Confirm, cancel, change dates, withdraw the change | the reservation |
| Reserve again | the former reservation |
| Save a room (name, capacity), take a room out of use | the room |
| Rename, delete a hotel | the hotel |
| Reserve, add a room, add a hotel | none: nothing exists yet; the id comes from the caller, as today |
| Maintenance | none, as today ([non-goal](overview.md#non-goals)) |

Every read that shows a reservation, a room or a hotel gives its version, in lists too, because operations start from lists.

### B2 Create, update and replay are three different things

The same in every feature.

| | Create | Update | Replay |
|---|---|---|---|
| What it is | A new operation for something that does not exist | A new operation on something that exists | The same operation once more |
| Identity of the operation | new | new | the one it had before |
| Version | none | the one the user has seen | the one it had before |
| The entity exists already | Refused with the code for it. Nothing is changed | needed | does not matter |
| The entity was changed since | – | conflict | answered as done, if the operation was done |
| Effect | at most one new entity | one change of the version seen | none |
| When the user changes the contents | a new create, with a new identity | a new update, with a new identity | **it is no replay any more**, but a new operation |

A create never turns into an update, an update never creates, and a replay never has an effect of its own. The front end does not turn one into another
either: changing something after a refused create needs the user's own "Save changes".

### B3 What is a change of the version

- Every real change of the entity gives a new version, whoever made it and through whichever operation.
- A command that changes nothing, such as saving the same name, keeps the version. It still needs the present one.
- The passing of time changes no version. A hold that has ended is told by its own code.
- A hotel added again with the id of a deleted one has a version that never equals an old one.

### B4 What the UI does with an answer

The same in every feature.

| Answer | UI |
|---|---|
| Done | Shows the result and reads what depends on it again. |
| Done earlier, and changed since | N4 |
| Conflict | Keeps the draft, reads and shows the present state, says that somebody changed it. Sends nothing by itself. |
| Refused by a rule | The message of the code, as today. The draft stays. Pressing again is a new operation (N2). |
| Failed for now, no answer, or a server error | Says so, or that the result is not known, and offers to try again. Trying again is the same operation (N2). |
| The operation is too old | Says that its result can no longer be found out, shows the present state. |
| Not signed in | Starts signing in by itself, as today. Drafts and unfinished operations are there afterwards (N9). |
| No right | Says so. Data that the user may no longer read disappears everywhere (V4). |

When the user changes the draft after a lost answer, the next press is a **new** operation.

### B5 One application, two deployments

- The same addresses, the same files and the same behaviour in the monolith and in front of the services.
- The only difference a user can meet is what remains in Availability after a failure in the middle, and it ends by itself.
- Both have the roles of their own setup, as today: in the monolith they are in the embedded IAM, for the services in their configuration.

## Agreed rules

Approved by the owner on 2026-12-31, N1, N2 and N8 with amendments that are worked in here. N1, N2, N5, N7 and N10 have the owner's changes of 2027-01-01 (R50 to R53). N9 is the owner's decision about drafts.
N10 puts together what was approved about the audit in several places, and names what is not decided.

### N1 The order in which a request is judged

1. **Authorization**: signed in, and the permission for the hotel that the command names. Refused with 401 or 403. The answer for a hotel without the right is the same whether it exists or not,
   and says nothing about a version, a state, or an earlier operation and its result.
2. **Identity**: one that is too old is refused; a known operation is answered from what is recorded about it (N2).
3. **Entity**: unknown, or not in this hotel: 404. The hotel of a command is what the caller says; that the entity is in it is checked here.
4. **Version**: an outdated one is a conflict, before any business rule. So everybody who acts on an old state hears the same.
5. **Business rules**, with their own codes.
6. **The write** checks the version once more, atomically. Whoever loses there gets the same conflict.

A request that cannot be read, or lacks its version or identity, may be refused as a bad request at any point before step 2.

**When the entity does not exist any more**, as after a deletion, step 1 needs nothing of it: the command names the hotel, and the **present** permissions of the caller are judged against it. The hotel is
a part of what the identity stands for, so nobody reaches an earlier result by naming another hotel.

### N2 The identity of an operation

**What it stands for**

- The UI makes a new identity each time the user starts an operation.
- It belongs to the user, and stands for the kind of operation, the hotel, the entity, the contents and the version. Once the operation was done or refused for good, this does not change for as long as
  it is remembered.
- Any of these different then needs a **new identity**, also after a definitive refusal. An identity that arrives with anything different is refused with a code of its own. Nothing is done, and the
  recorded outcome stays.
- After a **failure for now** nothing is remembered. The same identity with other contents is then a new operation and carried out as such, at most once. Nothing of the failed try can harm it, also not a
  message between the modules that arrives late.
- The identities of two users have nothing to do with each other. Nobody learns that somebody else has used one.
- Nothing is recorded about a malformed or unauthorized request.

**The outcomes**

| Outcome | Meaning | The same operation arrives again | What the UI offers |
|---|---|---|---|
| Done | It had its effect | Answered as done, nothing is done | – |
| Refused for good | It was judged and had no effect: a conflict or a business rule | The same refusal. It is not judged anew | The user decides. Pressing again is a **new** operation with a new identity, also with the same contents |
| Failed for now | It certainly had no effect and was not judged to the end, for example Availability could not be reached | It is carried out now | "Try again": the same identity and contents |
| Not known | No answer came, or the backend cannot tell itself | The backend finds out first. Done or refused: answered so. Certainly without effect: carried out now | "Try again": the same identity and contents |
| Still running | The same operation is being handled at this moment | It is not carried out a second time. The second request gets the result of the first, or the answer to try again later | "Try again": the same identity and contents |

- The UI takes a server error without a known code as "not known", never as refused.
- An operation whose result is not known is only ever repeated unchanged. When the user changes the contents instead, that is a new operation; the version, or
  the id of the entity for a create, makes sure that at most one of the two is done.
- "At most once" holds across several instances of a host, and when a host stops in the middle.

**How long**

| Where | Kept | Then |
|---|---|---|
| Backend, the record | 7 days after it was done or refused; can be configured | Removed regularly, in small portions |
| UI, the unfinished operation | 24 hours, and at most as long as the browser tab | "Try again" is not offered any more. The UI says that the result can no longer be found out, and shows the present state |

- The time of the backend is always longer than the one of the UI.
- **After the end the operation is not carried out.** The backend can tell that an identity is too old, also when its record is gone, and refuses it with a code
  of its own. An unknown old identity is therefore never taken for a new one. The user looks at the present state and may start a new operation.
- An identity is refused as too old before its record may be removed, so there is no gap between the two.

### N3 After a reload

- No change is ever sent again by itself.
- Before the UI sends an operation, it keeps in this browser tab what is needed to send exactly the same one again: identity, kind, contents and version (N9).
- After the reload the UI shows the present state **and** says that the result of the earlier operation is not known. It does not conclude the result from the
  present state, in either direction.
- The result comes only from the backend, by the identity. The user presses "Try again", and N2 says what happens. In no case is it done twice.
- "Not known to the backend" does not mean "failed": the first request can still be on its way. The UI does not say that it failed.
- The user can dismiss the message. When the tab was closed, or on another device, the UI shows the present state and claims nothing about an earlier
  operation.

### N4 Done earlier, and changed since

After a replay that is answered as done, the UI reads and shows the present state.

- The present state is still the result: the usual message that it was done.
- It was changed since: "This was done. The reservation has been changed since." No failure, and nothing is offered to be sent again.

### N5 A deletion that is repeated

- The replay of a completed deletion of a hotel is answered as done, although the hotel does not exist any more, for the user who sent it and still has the
  right for that hotel (N1).
- A **new** deletion or renaming of a deleted hotel is "not found".
- When a hotel was added again with the same id, the replay is still answered as done and does not touch the new hotel.
- After its time the deletion is refused as too old, like every other operation, also when its record is gone. Who has no right for the hotel hears only that (R52).

### N6 Chosen dates and changes by others

- The step "Change dates" never closes by itself and never removes the chosen days. Only the user leaves it.
- After each change of the reservation the step shows the present state, checks the chosen days again, and needs an explicit confirmation before it sends.
- **Possible again later:** while a colleague's proposal waits, the days cannot be sent. The step says so. When the proposal was withdrawn, confirmed or has
  run out, and new dates are possible, the days are checked again and can be confirmed.
- **No longer possible:** cancelled, over, or the time to confirm has passed. The days stay readable, with the reason, until the user leaves.
- Whether new dates are possible follows today's rule of the screen. The backend would accept a second proposal and replace the first one. That is not
  offered here, because it would remove a colleague's proposal, and the accepted screens do not offer it either.

### N7 Old callers

- The old addresses are removed at once.
- A change without a version, a hotel or an identity is a bad request from the first day. There is no time in which it is only warned about.
- A tab that was opened before the update shows its usual failure message until it is reloaded. The example gets no detection of an old front end.

### N8 A draft that cannot be saved

Two kinds of values are kept apart in every form:

| Value | Example | When the user may no longer read the entity |
|---|---|---|
| Entered by the user | The name they typed, the days they chose | Stays readable, with the reason why it cannot be saved, until the user leaves |
| Read from the backend | The present name and capacity, a field that is only filled in and was not touched, the state of a reservation | Disappears at once, from the screen, the cache and the browser tab |

- When a room was taken out of use, or a hotel was deleted, while somebody typed: the typed values stay visible with the reason. The present state is shown
  next to them as long as the user may read it.
- The permissions are read again before data of an entity is shown next to a restored draft, and before any change can be sent. A right that is not known yet
  counts neither as given nor as missing: the UI waits.

### N9 Drafts and unfinished operations in the browser tab

They survive a reload and a sign-in that ended. Today both lose them without a word.

| Kept | Contents |
|---|---|
| Add a room, add a hotel | What was typed, and the id chosen for the new entity |
| Change a room, name a hotel | Only the fields the user has touched, the id, and the version the user had seen |
| Change dates | The chosen days, the reservation, and the version the user had seen |
| New reservation | Nothing more: days, people and room are in the address already, and stay there |
| An unfinished operation | What N3 needs to repeat it exactly |

- **Where:** `sessionStorage` or something equal that belongs to one tab. No token, password or other credential, and no data of the backend for showing it
  later. The contents of an unfinished operation can include a field the user did not touch; they are only sent, never shown from there, and are removed
  when the right is gone.
- **For whom:** only for the same signed-in user and the same application: its address, identity host and client. This is checked before anything of it
  is shown.
- **After restoring:** nothing is sent. The present state and the permissions are read first; until then the form cannot be sent. The draft keeps the version the
  user had seen. When the entity has another version now, the draft is shown like after a conflict (S1, step 5), and only when the user confirms with the present
  state in view does the new version count.
- **Removed:** on signing out, when another user signs in, when the operation was done, when the user dismisses it, and 24 hours after the last change. What is
  too old is removed when the application starts. Closing the tab removes everything.
- **Dismissing** is also leaving the form, by the arrow, the cross or another place in the application, as today: the user is not asked. Being sent to the sign-in
  is not leaving.
- When the tab cannot keep anything, the forms work as today, without a message.
- It stays simple: each form says what its own draft is, and one small part of `shared` keeps and removes it. No generic framework for forms.

### N10 What the audit records

For operations that are audited today: rooms, hotels and maintenance. The commands of Reservations have no audit, and this Specification adds none. The record
names the user in every row.

| Case | Record | Status |
|---|---|---|
| Done | One, succeeded, in the transaction of the change | as before the write path |
| Refused by a rule or a conflict, or failed | One, failed | the same |
| No permission for the hotel of the command | One, denied | the same. For a hotel without the right it was "failed" before, with a 404 |
| The entity is unknown, or not in the hotel of the command (404) | One, failed | the same. The present code writes none for rooms and hotels: finding [A24](audit.md#execution-of-an-operation) |
| Replay that is answered from what is remembered, done or refused | None. The first request has its record | approved |
| Replay by a user who has lost the right | One, denied: like a first request without the right | follows from N1 |
| Request that cannot be read, or lacks its version or identity | None | approved |
| Identity that is too old, or was used for something else | One, failed | [D-17](decisions.md#d-17-a-refused-identity-in-the-audit), with the design |

- The audit tells nothing to the caller, so a record "failed" for an unknown entity is no hint in the sense of N1.
- When the host stops before the commit, or never learns its result, the record says "outcome unknown", as today. The repetition has its own.
- "Nothing is recorded" in N2 is about the memory of operations. It does not forbid the record of the audit that an operation was denied.
- Simultaneous copies of one operation have together one record of success.

## Edge cases

| Id | Case | Behaviour |
|---|---|---|
| K1 | Somebody deleted the hotel whose page is open | "Not found" is shown as today. A typed name stays readable (N8). |
| K2 | A room was taken out of use while somebody typed a name | Conflict first, then N8. |
| K3 | Double click | One operation, as today. |
| K4 | The user leaves the panel before the answer comes | As today: a late answer does not move the user. |
| K5 | The version changed, but not what the user edits | Still a conflict. The UI does not merge. |
| K6 | "Reserve again" was done, then a colleague cancelled the new reservation, then the replay comes | Answered as done. The UI opens the new reservation, which is cancelled (N4). No further one is made. Today the browser silently makes another one, a defect (E5). |
| K7 | Making a reservation is repeated after somebody cancelled it | The same: answered as done, the cancelled reservation is shown. |
| K8 | New dates are repeated with other days after a lost answer | A new operation with the old version: a conflict if the first one was done. The proposal that exists is shown and the other days stay as a draft (N6). Today the UI says that the other days are held, a defect (E6). |
| K9 | "Reserve again" while the confirmation of the former one was lost and the room is firmly taken for it | Refused, because the room is not free. Nothing changes. The user tries to confirm again, as today. |
| K10 | An old tab of the front end still sends requests without a version, or to an old address | N7 |
| K11 | "Change dates" is opened by its address while new dates are not possible | The step says why, like S5. Today it leads back to the reservation. |
| K12 | Somebody else reserves the same room at the same moment, so that Availability cannot save, but nobody changed the own reservation | The host tries again by itself. The user hears that the room is not available, or that it is done. "Try again" only when every try of the host loses. |
| K13 | The page is reloaded on a reservation that was just held and cannot be read | It says that the reservation is held, without the name of the room, which is not kept in the tab. |

K11 to K13 came with the solution design.

### Answers of the API that change with the audit

The requirements are R38 and R50 to R53. No screen changes: the UI sends the hotel, which it knows everywhere, and does not depend on the other answers.

| Endpoint | Case | Today | From now on |
|---|---|---|---|
| `my-rights` of the three modules | Access is refused, for example because the identity cannot be established | 500 | 403 |
| `GET /api/iam/me` | The same | 500 | 403 |
| The same endpoints | An unexpected failure, for example the source of the grants cannot be read | 500 | 500 |
| `GET /api/documents/{documentId}` in the EventSourcing example | The document does not exist | 500 | 404 |
| Every command on a reservation, room or hotel | The user has no right for its hotel | 404 for a change, 403 for a creation | 403 |
| The same | `hotelId` is missing | accepted for a change | 400 |
| The same | `version` or `operationId` is missing | 400 with `operation.malformed` | 400 without a code |
| The same | Done | `replayed` and `version`, which is `null` after a deletion | `version`; `{}` after a deletion. A replay gets the same |
| Deletion of a hotel | Repeated after its record was removed | 404 | 409 `operation.expired` |
| Commands that need a room which somebody else changes at the same moment | The race is lost | 503 `operation.try-again`, for maintenance 409 `concurrency-conflict` | the answer of the next try, such as `room.not-available` |

The text of a version has hyphens from now on; it stays opaque. Everything else answers as in [Answers](backend.md#answers). When the audit finds another refusal that is answered with 500, it is added here.

### Create and retry flows

The owner asked for an audit of all of them. B2 holds for each.

| Flow | Today | From now on |
|---|---|---|
| Add a room | With other values after a lost answer it silently sends a change of the room | S6 |
| Add a hotel | Opens the hotel and keeps the typed name as a draft | Stays; the same rule as S6 |
| Name a hotel that has no entry yet | Adds it; if somebody named it meanwhile, says so | Stays |
| Reserve | The same id only for the same request; "already made" counts as done | Stays for a replay, and shows the present state (K7) |
| Reserve again | Makes, reads and cancels from the browser; can silently make another reservation | S4, K6 |
| Change dates | Can report other days as held | K8 |
| Confirm, cancel, withdraw | Guesses from the present state whether the own command was done | S2, S3 |

## Texts

New texts are needed in English and Polish. The table gives their meaning; the exact words are shown to the owner with the first screen that has them.

| Place | Meaning |
|---|---|
| Room or hotel, conflict | Somebody changed it. Your entries are still here. Compare them with the present values and save again. |
| Room or hotel, present values | The present name and capacity next to the field that differs. |
| Take out of use or delete, conflict | Somebody changed it. Look at the present state and confirm again. |
| Add a room, already added | The room exists already. These are its stored values; what you typed is not saved yet. |
| Change dates, changed meanwhile | The reservation was changed. Check your days and confirm again. |
| Change dates, not possible now or any more (N6) | Why the days cannot be sent. They are still here. |
| After a reload or a sign-in (N3) | We do not know whether your earlier action was done. Try again: it is not done twice. |
| Done earlier, changed since (N4) | This was done. It has been changed since. |
| Draft that cannot be saved (N8) | Why it cannot be saved. |
| Unfinished operation that is too old (N2) | The result can no longer be found out. This is the present state. |

The messages for a conflict of a reservation exist already. The message about a former reservation that was not cancelled goes only under V2.

## Acceptance scenarios

Each is tested in the monolith and with the services, unless it says otherwise. T37 to T45 came with the audit. The criteria are in the
[overview](overview.md#acceptance-criteria--verification).

| Id | Given | When | Then | Criterion |
|---|---|---|---|---|
| T1 | Two users see the same version | both send a command, one after the other and at the same moment | exactly one is done; the other is a conflict and changes nothing | AC1 |
| T2 | An entity | a command without a version, or with one that cannot be read | bad request, nothing changes | AC2 |
| T3 | A hotel deleted and added again with the same id | a rename with the version from before | conflict | AC3 |
| T4 | A cancelled reservation and an old version | confirm | conflict, not "cancelled" | AC28 |
| T5 | An outdated version, and a user without the permission for the hotel | any command | 403, never a conflict | AC28 |
| T6 | A completed operation, once a change and once a deletion of a hotel; the user has lost the right since | the same operation again | 403, the same as for a hotel that never existed; nothing about the earlier operation | AC28 |
| T7 | A room changed by somebody else, a typed draft | save | draft and present values are shown; no further request until the user presses | AC4 |
| T8 | A completed command whose answer was lost, and a change by somebody else since | the same operation again | answered as done, done once; the present state is shown, with the message of N4 | AC5 |
| T9 | As T8 | a new operation with the same old version | conflict | AC5 |
| T10 | An operation that was done, and one that was refused for good | the same identity with other contents, another version, another entity, another hotel or another kind of operation | refused with its own code; nothing is done; the recorded outcome stays | AC29 |
| T11 | A completed operation of user A | user B sends the same identity | it is judged as B's own operation and tells nothing about A | AC29 |
| T11a | A holds a room for Monday | B uses the same operation UUID for a different reservation in that room for Tuesday | Both periods are held independently. Each retry recovers its own hold. Confirming or releasing one leaves the other intact. | AC29, I5 |
| T12 | A lost answer | the page is reloaded | nothing is sent; the present state is shown, and that the result is not known | AC30 |
| T13 | As T12, once with the operation done and once not, and each time with a change by a colleague that makes the present state look like the opposite | "Try again" | the answer is the right one in both cases, and nothing is done twice | AC30 |
| T14 | A deleted hotel | the same deletion again; a new deletion; the same again after the hotel was added anew | done; not found; done, and the new hotel stays | AC5 |
| T15 | The time to confirm of a reservation has passed | "Reserve again" | one request; the new one is waiting, the former one is cancelled | AC6 |
| T16 | Each case of the failure table | "Reserve again", then the same again | Reservations has both changes or none; never two new ones | AC6, AC6a |
| T17 | "Reserve again" was done, its answer lost, and the new reservation was cancelled | the same again | no further reservation; the cancelled one is shown. Fails before the repair | AC31 |
| T18 | A proposal was held, its answer lost | other days are sent | never reported as held; the existing proposal is shown, the other days stay. Fails before the repair | AC31 |
| T19 | A room was added, the answer was lost | "Add room" with other values | no change of the room; it is opened with the draft | AC23 |
| T20 | Chosen days; the reservation is changed so that new dates stay possible | the step is open | the days stay, are checked again, and are sent only after a new confirmation | AC4 |
| T21 | Chosen days; a colleague proposes other dates and withdraws them later | the step is open | the days stay throughout; they cannot be sent while the proposal waits, and can be confirmed afterwards | AC4 |
| T22 | Chosen days; the reservation is cancelled | the step is open | the step stays open with the reason and the days | AC4 |
| T23 | A typed name; the room is taken out of use, or the hotel is deleted | save | the typed name stays readable, with the reason | AC4 |
| T24 | The right to rooms is taken away | any screen is read again | no name, capacity or state of a room from the cache | R21 |
| T25 | A panel opened by its address | the page is loaded or reloaded, also after signing in | the panel is shown | AC20 |
| T26 | An operation refused for good, whose reason has gone since | the same again; then a new operation with the same contents | the same refusal; then done | AC29 |
| T27 | Availability cannot be reached, later it can | the same operation again | done once | AC29 |
| T28 | An operation | it arrives twice at the same moment, also at two instances of the host; or the host stops in the middle and it arrives again | done once; never a second reservation. A hold the stopped host left is in the failure table | AC29 |
| T29 | A malformed request, an unauthorized one | it is sent | nothing is recorded; the identity can still be used | AC29 |
| T30 | An operation done, and one not done, both older than the backend keeps them, the records removed; a deletion among them | the same again | refused as too old; nothing is done. Without the right: 403 | AC32, AC54 |
| T31 | Records of every age and outcome | the cleaning | only what is already refused as too old is removed | AC32 |
| T32 | Input in each form | the page is reloaded; the sign-in ends, also because of a read in the background | the input is there, nothing was sent, and the form cannot be sent before state and permissions were read | AC33 |
| T33 | A draft; the entity was changed while the user was away | the draft is restored | the present state is shown next to it; no request carries the new version before the user confirms | AC33 |
| T34 | A draft or an unfinished operation | signing out; another user signs in; the operation is done; the form is left; 24 hours pass | it is gone from the tab, and nothing of it was shown to the other user | AC33 |
| T35 | A form with one touched and one untouched field | the right to read is taken away, also between leaving and restoring | the typed value stays with the reason; the untouched value and all data of the entity are gone, also from the tab | AC34 |
| T36 | Any use of the application | the contents of the tab storage are read | no access token, ID token or password, and nothing that was only read from the backend, except in an unfinished operation | AC33 |
| T37 | A user whose access is refused | each `my-rights` and the own profile are read | 403. Fails before the repair | AC42 |
| T38 | The source of the grants fails unexpectedly | the same | 500, never 403 or 404 | AC42 |
| T39 | EventSourcing, no document with this id | the document is read | 404. Fails before the repair | AC42 |
| T40 | An unknown room, and one of another hotel, named with a hotel the user has the right for; the same for reservations | it is changed, taken out of use, confirmed or cancelled | the same 404 for both, nothing changes, and for a room one failed audit record each. Fails before the repair | AC48, AC52 |
| T41 | An audited operation: done, refused by a rule, refused as a conflict, denied | it is sent once, and then the same again | the first request leaves the record of N10. The replay of a done or refused one leaves none | AC48 |
| T42 | A done operation; the user has lost the right since | the same again | T6, and the audit has the record of N10 for a request without the right | AC48 |
| T43 | A user's command with an outdated version, in a host that repeats lost races by itself | it is sent | refused as a conflict after one try; it is not repeated by the host | AC1, AC48 |
| T44 | Maintenance, which has no version of the user | two changes at the same moment | one is done, the other gets the answer of its next try | AC48, AC55 |
| T45 | The new use case of AC50 | a first request, a replay, a conflict, a refusal by its rule, a request without the right | the answers of [Answers](backend.md#answers), without code of its own for the order, the memory, the audit or the errors | AC50 |
| T46 | A first try left a hold and nothing in Reservations | the same identity again, with the same days and with others | done; exactly the days that are stored are held, and they can be confirmed | AC53 |
| T47 | As T46, the second try is done | `HoldRoom` and `ReleaseHold` of the first try arrive once more, in each order | the stored days stay held and can be confirmed. Fails before the repair | AC53 |
| T48 | Two requests with one identity and different days, at two hosts | they arrive at the same moment; the first one is done, or fails after its hold | after success the second is refused as used for something else, after a failure it is done with its own days; never both | AC53 |
| T49 | Two users, one room, the same days | they reserve at the same moment | one is done, the other is refused as not available | AC55 |
| T50 | A user with the right for one hotel | each command names another hotel, one that exists and one that does not | 403, the same bytes | AC52 |
| T51 | A reservation that waits, and one with proposed dates | exactly the days it holds are proposed again | refused as today, `room.not-available` | R46 |
