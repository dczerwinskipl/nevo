# Write the domain models of the booking system

The business rules of the three modules, tested without a host or a database (R2, AC2). No framework part is needed yet, so this can be done before the API is approved.

## Scope

`NEvo.Booking.RoomManagement.Domain`, `NEvo.Booking.Availability.Domain` and `NEvo.Booking.Reservations.Domain` in `examples/BookingSystem`. They reference `LanguageExt` only.

| Module | Rules |
|---|---|
| RoomManagement | Hotel, name, capacity, status. An inactive room cannot be edited; deactivation is final |
| Availability | Two valid claims on a room never overlap, whether reservation or maintenance. A claim is a hold with an end, or firm. A hold that has ended counts as absent. Confirming a firm claim succeeds again. A deactivated room takes no new claims and keeps the existing ones. Maintenance: `Planned`, then `Completed` (also early) or `Cancelled`; only planned maintenance can be changed |
| Reservations | `Pending`, `Confirmed`, `Cancelled`. A changed period is a proposal with its own hold id; status and period stay until it is confirmed (D9). A cancelled reservation cannot change. The period starts in the future |

- Periods are whole days with the end excluded (D12). Two periods that only touch do not overlap.
- The current time is always a parameter.
- **A refusal is a value of the domain with a stable code**, for example `room.not-available`, `room.unknown` and `hold.expired`. The domain does not know `MessageRefusedException`; the handlers translate later.
- Which claim is given up (the earlier proposal, or the old period after confirming) is a result of the domain, so that the handlers only publish it.
- Identifiers of other modules are plain `Guid` values. There is no shared domain project.

## Tests

In `tests/NEvo.Booking.Tests`: every rule above, with the borders: touching periods, a hold that ends exactly now, completing maintenance early, a second proposal, confirming with and without a proposal.

## Verification

- `dotnet build` and `dotnet test` from the root
