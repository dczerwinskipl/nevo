using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement;

/// <summary>The caller chooses the id: it is the hotel of rooms and roles that gets a name, or a new one.</summary>
[RequirePermission<ManageHotels>]
public sealed record AddHotel(Guid HotelId, string Name) : Command;

[RequirePermission<ManageHotels>]
public sealed record RenameHotel(Guid HotelId, string Name) : Command;

[RequirePermission<ManageHotels>]
public sealed record DeleteHotel(Guid HotelId) : Command;

[Audited("hotels.add")]
public sealed class AddHotelHandler(RoomManagementDbContext db, IAuditLog audit) : ICommandHandler<AddHotel>
{
    public async Task<Either<Exception, Unit>> HandleAsync(AddHotel command, IMessageContext context, CancellationToken cancellationToken)
    {
        // Before the name: a repeated request learns that the hotel is there, whatever it says.
        if (await db.Hotels.AnyAsync(hotel => hotel.Id == command.HotelId, cancellationToken))
        {
            return Refusals.HotelAlreadyAdded.ToException();
        }

        return await Hotel.Add(command.HotelId, command.Name)
            .MapLeft(RefusalTranslation.ToException)
            .BindAsync(async hotel =>
            {
                db.Hotels.Add(hotel);
                audit.Record(new AuditEvent("hotel.added", Target: $"hotel:{hotel.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, Unit>(unit);
            });
    }
}

[Audited("hotels.rename")]
public sealed class RenameHotelHandler(IAuthorizer authorizer, RoomManagementDbContext db, IAuditLog audit) : ICommandHandler<RenameHotel>
{
    public Task<Either<Exception, Unit>> HandleAsync(RenameHotel command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadHotelForChangeAsync(db, command.HotelId, cancellationToken)
            .BindAsync(hotel => hotel.Rename(command.Name)
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(async _ =>
                {
                    audit.Record(new AuditEvent("hotel.renamed", Target: $"hotel:{hotel.Id}"));
                    await db.SaveChangesAsync(cancellationToken);
                    return Right<Exception, Unit>(unit);
                }));
}

[Audited("hotels.delete")]
public sealed class DeleteHotelHandler(IAuthorizer authorizer, RoomManagementDbContext db, IAuditLog audit) : ICommandHandler<DeleteHotel>
{
    public Task<Either<Exception, Unit>> HandleAsync(DeleteHotel command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadHotelForChangeAsync(db, command.HotelId, cancellationToken)
            .BindAsync(async hotel =>
            {
                // Rooms out of use count too. A room registered at this moment stays in a hotel without a name, which is allowed.
                if (await db.Rooms.AnyAsync(room => room.HotelId == hotel.Id, cancellationToken))
                {
                    return Refusals.HotelHasRooms.ToException();
                }

                db.Hotels.Remove(hotel);
                audit.Record(new AuditEvent("hotel.deleted", Target: $"hotel:{hotel.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, Unit>(unit);
            });
}

internal static class HotelPersistence
{
    public static Task<Either<Exception, Hotel>> LoadHotelForChangeAsync(
        this IAuthorizer authorizer, RoomManagementDbContext db, Guid hotelId, CancellationToken cancellationToken) =>
        authorizer.For<ManageHotels>().Query(db.Hotels)
            .Where(hotel => hotel.Id == hotelId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new HotelNotFoundException(hotelId));
}
