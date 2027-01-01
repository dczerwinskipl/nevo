using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Operations;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>
/// Reserves the room and period of a waiting reservation once more, under a new id the caller chooses, and cancels the former
/// one. The answer has the version of the new reservation.
/// </summary>
[RequirePermission<ManageReservations>]
public sealed record ReserveAgain(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid ReservationId,
    [property: JsonRequired] Guid NewReservationId,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedReservation>, IRepeatableMessage;

public sealed class ReserveAgainHandler(
    ReservationsDbContext db, ICommandDispatcher commands, IDomainEventDispatcher domainEvents,
    IOptions<ReservationOptions> options, TimeProvider clock)
    : ICommandHandler<ReserveAgain, SavedReservation>
{
    public Task<Either<Exception, SavedReservation>> HandleAsync(
        ReserveAgain command, IMessageContext context, CancellationToken cancellationToken) =>
        db.FindInHotelAsync(command.HotelId, command.ReservationId, cancellationToken)
            .BindAsync(reservation => db.RequireVersion(reservation, command.Version))
            .BindAsync(former => ReserveAgainAsync(former, new ReservationId(command.NewReservationId), cancellationToken));

    private Task<Either<Exception, SavedReservation>> ReserveAgainAsync(
        Reservation former, ReservationId newId, CancellationToken cancellationToken)
    {
        var timeToConfirm = options.Value.TimeToConfirm;
        return former.ReserveAgain(newId, new HoldId(Guid.NewGuid()), timeToConfirm, clock.GetUtcNow())
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(async next => await db.Reservations.AnyAsync(reservation => reservation.Id == newId, cancellationToken)
                ? Refusals.ReservationAlreadyMade.ToException()
                : await SaveAndHoldAsync(former, next, timeToConfirm, cancellationToken));
    }

    // One save for both reservations. The event of the former one comes after the hold, so that both hosts do the same in the
    // same order, and a former hold that is still valid refuses the new one.
    private async Task<Either<Exception, SavedReservation>> SaveAndHoldAsync(
        Reservation former, Reservation next, TimeSpan timeToConfirm, CancellationToken cancellationToken)
    {
        var added = db.Reservations.Add(next);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            added.State = EntityState.Detached;
            if (await db.Reservations.AsNoTracking().AnyAsync(x => x.Id == next.Id, cancellationToken))
            {
                return Refusals.ReservationAlreadyMade.ToException();
            }

            throw;
        }

        // The other module is asked last.
        var hold = next.AskToHold(next.HoldId, next.Period, timeToConfirm);
        return await commands.DispatchAsync(hold, cancellationToken)
            .BindAsync(_ => domainEvents.DispatchAsync(former, cancellationToken))
            .MapAsync(_ => new SavedReservation(db.VersionOf(next)))
            .ReleaseOnFailureAsync(hold, commands);
    }
}
