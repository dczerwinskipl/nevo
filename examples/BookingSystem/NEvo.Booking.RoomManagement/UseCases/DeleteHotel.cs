using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Operations;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement.UseCases;

[RequirePermission<ManageHotels>]
public sealed record DeleteHotel(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command, IRepeatableMessage;

[Audited("hotels.delete")]
public sealed class DeleteHotelHandler(RoomManagementDbContext db, IAuditLog audit)
    : ICommandHandler<DeleteHotel>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        DeleteHotel command, IMessageContext context, CancellationToken cancellationToken)
    {
        var hotel = await db.Hotels.SingleOrDefaultAsync(x => x.Id == command.HotelId, cancellationToken);
        if (hotel is null)
        {
            return new HotelNotFoundException(command.HotelId);
        }

        return await db.RequireVersion(hotel, command.Version)
            .BindAsync(async current =>
            {
                // Rooms out of use count too. A room registered at this moment stays in a hotel without a name, which is allowed.
                if (await db.Rooms.AnyAsync(room => room.HotelId == current.Id, cancellationToken))
                {
                    return Refusals.HotelHasRooms.ToException();
                }

                db.Hotels.Remove(current);
                audit.Record(new AuditEvent("hotel.deleted", Target: $"hotel:{current.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, Unit>(unit);
            });
    }
}
