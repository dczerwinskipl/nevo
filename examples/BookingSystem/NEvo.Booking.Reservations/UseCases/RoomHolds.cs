using LanguageExt;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Reservations.Domain;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Transactions;

using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>
/// Coordinates holds with Availability: asks to hold a room, releases the hold if the hold or what followed it failed,
/// and translates a cross-service concurrency refusal into <see cref="ConcurrencyConflictException"/> so the host can retry it.
/// </summary>
internal static class RoomHolds
{
    // The cleanup has a time of its own: the one of the request may be over, which can be why it failed.
    private static readonly TimeSpan CleanupTime = TimeSpan.FromSeconds(5);

    internal static Exception AvailabilityError(Exception error) =>
        error is MessageRefusedException { Code: ConcurrencyConflictException.Code }
            ? new ConcurrencyConflictException(innerException: error)
            : error;

    /// <summary>What Availability is asked, so that nobody else gets the room in this period.</summary>
    public static HoldRoom AskToHold(this Reservation reservation, HoldId holdId, Period period, TimeSpan duration) => new(
        holdId.Value, reservation.Id.Value, reservation.HotelId.Value, reservation.RoomId.Value, period.Start, period.End, duration);

    /// <summary>
    /// Releases the hold when it, or what followed it, failed, also when no answer says whether there is one. The failure is
    /// returned unchanged. A release that fails changes nothing: the hold ends by itself.
    /// </summary>
    public static async Task<Either<Exception, TResult>> ReleaseOnFailureAsync<TResult>(
        this Task<Either<Exception, TResult>> holding, HoldRoom hold, ICommandDispatcher commands)
    {
        var result = await holding;
        if (result.IsLeft)
        {
            using var cleanup = new CancellationTokenSource(CleanupTime);
            await commands.DispatchAsync(new ReleaseHold(hold.HoldId), cleanup.Token);
        }

        return result.MapLeft(AvailabilityError);
    }
}
