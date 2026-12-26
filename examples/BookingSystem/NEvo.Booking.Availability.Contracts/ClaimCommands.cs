using NEvo.Messaging.Cqrs.Commands;

namespace NEvo.Booking.Availability.Contracts;

// The commands of other modules. They carry no permission: who may ask is checked on the command of the user, in the module that
// sends them. Each can be repeated without harm. Each can also lose a race for the room: then nothing is stored, and the refusal has
// the general code of NEvo, concurrency-conflict.

/// <summary>
/// Claims a room for whole days, the last one free, for a limited time. Availability sets the end with its own clock.
/// Refused as <c>room.not-available</c> or <c>room.unknown</c> (also a room of another hotel).
/// A period that does not end after it starts, or a duration that is not positive, is a fault of the sender and not a refusal.
/// </summary>
/// <param name="HoldId">Chosen by the sender; confirming and releasing name it.</param>
public sealed record HoldRoom(
    Guid HoldId, Guid ReservationId, Guid HotelId, Guid RoomId, DateOnly Start, DateOnly End, TimeSpan Duration) : Command;

/// <summary>Makes a hold firm. Refused as <c>hold.expired</c>. Firm already: success.</summary>
public sealed record ConfirmClaim(Guid HoldId) : Command;

/// <summary>Removes a hold that is not firm. Nothing there: success.</summary>
public sealed record ReleaseHold(Guid HoldId) : Command;
