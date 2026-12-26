# Write the walkthrough of the booking system

The document a reader of the example starts with: why begin with a monolith, and what a split costs (AC8, D7). The id `guides.example-app-walkthrough` stays (C7).

## Scope

- **Rewrite `guides.example-app-walkthrough`:**
  1. the three modules and what each decides;
  2. one scenario in the monolith: register a room, reserve, confirm, change the period, cancel. The new period has
     no day in common with the old one. Say why: two claims on a room never overlap, also those of one reservation, so extending, shortening or shifting a stay by a few days is refused as
     `room.not-available`. For that, reception cancels and reserves again, and can lose the room in between;
  3. the same scenario with three services, and what changed: only hosts and configuration;
  4. what a failure does in each setup. The table in "Failure & transaction semantics" is the core, with steps the reader can repeat, for example stopping Availability;
  5. when to use a command and when an event;
  6. accepted trade-offs: Reservations and Availability know each other; no reservations while Availability is down; a firm claim that Reservations does not know (R15);
  7. what comes later: a saga, a separate transaction in the monolith.
- `examples/BookingSystem/README.md`: projects, start commands, link to the guide.
- `guides.cross-service-messaging`: cleaning up after a failed call, with the handlers of Reservations as the example.
- `guides.audit`: one log for several modules in one database, and the named default store.
- `project.known-issues`: the entry about client credentials points to `ServiceBDispatch.cs`; point it to `ServiceHosting`.

Explain the example, not the history of this Specification: no numbers of findings or decisions in `docs/`.

## Verification

- `nevo-specflow docs check` (`--write` for the generated index)
- Run every command and request of the walkthrough in both setups, exactly as written, and record the result. This needs Docker.
