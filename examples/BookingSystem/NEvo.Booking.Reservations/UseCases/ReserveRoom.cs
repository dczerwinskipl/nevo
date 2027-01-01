using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Operations;

using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>The caller chooses the id of the new reservation. Days are whole, and the last one is free.</summary>
[RequirePermission<ManageReservations>]
public sealed record ReserveRoom(
    [property: JsonRequired] Guid ReservationId,
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid RoomId,
    [property: JsonRequired] DateOnly Start,
    [property: JsonRequired] DateOnly End,
    [property: JsonRequired] Guid OperationId) : Command<SavedReservation>, IRepeatableMessage;

public sealed class ReserveRoomHandler(
    ReservationsDbContext db, ICommandDispatcher commands, IOptions<ReservationOptions> options, TimeProvider clock)
    : ICommandHandler<ReserveRoom, SavedReservation>
{
    public async Task<Either<Exception, SavedReservation>> HandleAsync(
        ReserveRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        var id = new ReservationId(command.ReservationId);
        if (await db.Reservations.AnyAsync(reservation => reservation.Id == id, cancellationToken))
        {
            return Refusals.ReservationAlreadyMade.ToException();
        }

        var holdId = new HoldId(Guid.NewGuid());
        var timeToConfirm = options.Value.TimeToConfirm;
        return await Period.Create(command.Start, command.End)
            .Bind(period => Reservation.Reserve(
                id, new HotelId(command.HotelId), new RoomId(command.RoomId), period, holdId, timeToConfirm, clock.GetUtcNow()))
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(reservation => SaveAndHoldAsync(reservation, timeToConfirm, cancellationToken));
    }

    private async Task<Either<Exception, SavedReservation>> SaveAndHoldAsync(
        Reservation reservation, TimeSpan timeToConfirm, CancellationToken cancellationToken)
    {
        var added = db.Reservations.Add(reservation);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            added.State = EntityState.Detached;
            if (await db.Reservations.AsNoTracking().AnyAsync(x => x.Id == reservation.Id, cancellationToken))
            {
                return Refusals.ReservationAlreadyMade.ToException();
            }

            throw;
        }

        // The other module is asked last.
        var hold = reservation.AskToHold(reservation.HoldId, reservation.Period, timeToConfirm);
        return await commands.DispatchAsync(hold, cancellationToken)
            .MapAsync(_ => new SavedReservation(db.VersionOf(reservation)))
            .ReleaseOnFailureAsync(hold, commands);
    }
}
