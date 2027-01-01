using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Operations;
using NEvo.Messaging.Outbox;

namespace NEvo.Booking.Reservations;

/// <summary>Confirms the reservation, or its changed period.</summary>
[RequirePermission<ManageReservations>]
public sealed record ConfirmReservation(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid ReservationId,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedReservation>, IRepeatableMessage;

public sealed class ConfirmReservationHandler(
    ReservationsDbContext db, ICommandDispatcher commands, IDomainEventDispatcher domainEvents)
    : ICommandHandler<ConfirmReservation, SavedReservation>
{
    public async Task<Either<Exception, SavedReservation>> HandleAsync(
        ConfirmReservation command, IMessageContext context, CancellationToken cancellationToken)
    {
        var id = new ReservationId(command.ReservationId);
        var hotelId = new HotelId(command.HotelId);
        var reservation = await db.Reservations.SingleOrDefaultAsync(
            x => x.Id == id && x.HotelId == hotelId, cancellationToken);
        if (reservation is null)
        {
            return new ReservationNotFoundException(command.ReservationId);
        }

        return await db.RequireVersion(reservation, command.Version)
            .Bind(current => current.Confirm().MapLeft(RefusalExtensions.ToException).Map(_ => current))
            .BindAsync(async current =>
            {
                await db.SaveChangesAsync(cancellationToken);
                return await domainEvents.DispatchAsync(current, cancellationToken)
                    .BindAsync(_ => ConfirmClaimAsync(new ConfirmClaim(current.HoldId.Value), cancellationToken))
                    .MapAsync(_ => new SavedReservation(db.VersionOf(current)));
            });
    }

    private async Task<Either<Exception, Unit>> ConfirmClaimAsync(ConfirmClaim ask, CancellationToken cancellationToken)
    {
        var answer = await commands.DispatchAsync(ask, cancellationToken);

        // Only a missing answer is worth a second call, with the same message, so that the inbox recognizes it. A module in the
        // same host always answers.
        var unanswered = answer.Match(Right: _ => false, Left: error => error is MessageReceiverUnavailableException);
        return (unanswered ? await commands.DispatchAsync(ask, cancellationToken) : answer)
            .MapLeft(RoomHolds.AvailabilityError);
    }
}
