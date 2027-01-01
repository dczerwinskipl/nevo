using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Operations;

namespace NEvo.Booking.Reservations;

/// <summary>Proposes another period, which must have no day in common with the one the reservation holds.</summary>
[RequirePermission<ManageReservations>]
public sealed record ChangeReservationPeriod(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid ReservationId,
    [property: JsonRequired] DateOnly Start,
    [property: JsonRequired] DateOnly End,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedReservation>, IRepeatableMessage;

public sealed class ChangeReservationPeriodHandler(
    ReservationsDbContext db, ICommandDispatcher commands, IDomainEventDispatcher domainEvents,
    IOptions<ReservationOptions> options, TimeProvider clock)
    : ICommandHandler<ChangeReservationPeriod, SavedReservation>
{
    public async Task<Either<Exception, SavedReservation>> HandleAsync(
        ChangeReservationPeriod command, IMessageContext context, CancellationToken cancellationToken)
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
            .BindAsync(current => Period.Create(command.Start, command.End)
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(period => ProposeAsync(current, period, cancellationToken)));
    }

    private Task<Either<Exception, SavedReservation>> ProposeAsync(
        Reservation reservation, Period period, CancellationToken cancellationToken)
    {
        var holdId = new HoldId(Guid.NewGuid());
        var timeToConfirm = options.Value.TimeToConfirm;
        var hold = reservation.AskToHold(holdId, period, timeToConfirm);

        return reservation.ProposePeriod(period, holdId, timeToConfirm, clock.GetUtcNow())
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(async _ =>
            {
                await db.SaveChangesAsync(cancellationToken);
                return await HoldAndGiveUpEarlierAsync(hold, reservation, cancellationToken);
            });
    }

    // The new period is held before an earlier proposal is given up. The other way round, a proposal that shares a day with the
    // earlier one would be accepted in one host and refused between services.
    private Task<Either<Exception, SavedReservation>> HoldAndGiveUpEarlierAsync(
        HoldRoom hold, Reservation reservation, CancellationToken cancellationToken) =>
        commands.DispatchAsync(hold, cancellationToken)
            .BindAsync(_ => domainEvents.DispatchAsync(reservation, cancellationToken))
            .MapAsync(_ => new SavedReservation(db.VersionOf(reservation)))
            .ReleaseOnFailureAsync(hold, commands);
}
