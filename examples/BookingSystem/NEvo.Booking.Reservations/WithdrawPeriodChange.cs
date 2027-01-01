using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Operations;

namespace NEvo.Booking.Reservations;

[RequirePermission<ManageReservations>]
public sealed record WithdrawPeriodChange(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid ReservationId,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedReservation>, IRepeatableMessage;

public sealed class WithdrawPeriodChangeHandler(ReservationsDbContext db, IDomainEventDispatcher domainEvents)
    : ICommandHandler<WithdrawPeriodChange, SavedReservation>
{
    public async Task<Either<Exception, SavedReservation>> HandleAsync(
        WithdrawPeriodChange command, IMessageContext context, CancellationToken cancellationToken)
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
            .Bind(current => current.WithdrawProposal().MapLeft(RefusalExtensions.ToException).Map(_ => current))
            .BindAsync(async current =>
            {
                await db.SaveChangesAsync(cancellationToken);
                return await domainEvents.DispatchAsync(current, cancellationToken)
                    .MapAsync(_ => new SavedReservation(db.VersionOf(current)));
            });
    }
}
