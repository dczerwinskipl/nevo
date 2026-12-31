using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.Operations;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement;

/// <summary>The caller chooses the id: it is the hotel of rooms and roles that gets a name, or a new one.</summary>
[RequirePermission<ManageHotels>]
public sealed record AddHotel(Guid HotelId, string Name, Guid OperationId) : Command, IUserOperation;

[RequirePermission<ManageHotels>]
public sealed record RenameHotel(Guid HotelId, string Name, Guid OperationId, string Version) : Command, IVersionedOperation;

[RequirePermission<ManageHotels>]
public sealed record DeleteHotel(Guid HotelId, Guid OperationId, string Version) : Command, IVersionedOperation;

[Audited("hotels.add")]
public sealed class AddHotelHandler(RoomManagementDbContext db, IAuditLog audit, CurrentOperation operation) : ICommandHandler<AddHotel>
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
                operation.Made(hotel.Version);
                return Right<Exception, Unit>(unit);
            });
    }
}

[Audited("hotels.rename")]
public sealed class RenameHotelHandler(IAuthorizer authorizer, RoomManagementDbContext db, IAuditLog audit, CurrentOperation operation)
    : ICommandHandler<RenameHotel>
{
    public Task<Either<Exception, Unit>> HandleAsync(RenameHotel command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadHotelForChangeAsync(db, command.HotelId, command.Version, cancellationToken)
            .BindAsync(hotel => hotel.Rename(command.Name)
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ =>
                {
                    audit.Record(new AuditEvent("hotel.renamed", Target: $"hotel:{hotel.Id}"));
                    return db.SaveHotelAsync(hotel, operation, cancellationToken);
                }));
}

[Audited("hotels.delete")]
public sealed class DeleteHotelHandler(IAuthorizer authorizer, RoomManagementDbContext db, IAuditLog audit) : ICommandHandler<DeleteHotel>
{
    public Task<Either<Exception, Unit>> HandleAsync(DeleteHotel command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadHotelForChangeAsync(db, command.HotelId, command.Version, cancellationToken)
            .BindAsync(async hotel =>
            {
                // Rooms out of use count too. A room registered at this moment stays in a hotel without a name, which is allowed.
                if (await db.Rooms.AnyAsync(room => room.HotelId == hotel.Id, cancellationToken))
                {
                    return Refusals.HotelHasRooms.ToException();
                }

                db.Hotels.Remove(hotel);
                audit.Record(new AuditEvent("hotel.deleted", Target: $"hotel:{hotel.Id}"));
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                    return Right<Exception, Unit>(unit);
                }
                catch (DbUpdateConcurrencyException)
                {
                    return HotelPersistence.Conflict();
                }
            });
}

internal static class HotelPersistence
{
    public static Task<Either<Exception, Hotel>> LoadHotelForChangeAsync(
        this IAuthorizer authorizer, RoomManagementDbContext db, Guid hotelId, string version, CancellationToken cancellationToken) =>
        authorizer.For<ManageHotels>().Query(db.Hotels)
            .Where(hotel => hotel.Id == hotelId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new HotelNotFoundException(hotelId))
            .BindAsync(hotel => hotel.Version.ToString("N") == version
                ? Right<Exception, Hotel>(hotel)
                : Left<Exception, Hotel>(Conflict()));

    public static async Task<Either<Exception, Unit>> SaveHotelAsync(
        this RoomManagementDbContext db, Hotel hotel, CurrentOperation operation, CancellationToken cancellationToken)
    {
        // Even a no-op must test the original token in the UPDATE.
        db.Entry(hotel).Property(x => x.Version).IsModified = true;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            operation.Made(hotel.Version);
            return unit;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict();
        }
    }

    public static MessageRefusedException Conflict() => new("concurrency-conflict", "The hotel changed.");
}
