using System.Text.Json.Serialization;
using LanguageExt;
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

[RequirePermission<ManageReservations>]
public sealed record WithdrawPeriodChange(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid ReservationId,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedReservation>, IRepeatableMessage;

public sealed class WithdrawPeriodChangeHandler(ReservationsDbContext db, IDomainEventDispatcher domainEvents)
    : ICommandHandler<WithdrawPeriodChange, SavedReservation>
{
    public Task<Either<Exception, SavedReservation>> HandleAsync(
        WithdrawPeriodChange command, IMessageContext context, CancellationToken cancellationToken) =>
        db.FindInHotelAsync(command.HotelId, command.ReservationId, cancellationToken)
            .BindAsync(reservation => db.RequireVersion(reservation, command.Version))
            .BindAsync(current => current.WithdrawProposal().MapLeft(RefusalExtensions.ToException).Map(_ => current))
            .BindAsync(async current =>
            {
                await db.SaveChangesAsync(cancellationToken);
                return await domainEvents.DispatchAsync(current, cancellationToken)
                    .MapAsync(_ => new SavedReservation(db.VersionOf(current)));
            });
}
