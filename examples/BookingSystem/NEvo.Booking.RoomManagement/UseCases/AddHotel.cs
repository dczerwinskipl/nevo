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

/// <summary>The caller chooses the id: it is the hotel of rooms and roles that gets a name, or a new one.</summary>
[RequirePermission<ManageHotels>]
public sealed record AddHotel(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] string Name,
    [property: JsonRequired] Guid OperationId) : Command<SavedHotel>, IRepeatableMessage;

[Audited("hotels.add")]
public sealed class AddHotelHandler(RoomManagementDbContext db, IAuditLog audit)
    : ICommandHandler<AddHotel, SavedHotel>
{
    public async Task<Either<Exception, SavedHotel>> HandleAsync(
        AddHotel command, IMessageContext context, CancellationToken cancellationToken)
    {
        // Before the name: a repeated request learns that the hotel is there, whatever it says.
        if (await db.Hotels.AnyAsync(hotel => hotel.Id == command.HotelId, cancellationToken))
        {
            return Refusals.HotelAlreadyAdded.ToException();
        }

        return await Hotel.Add(command.HotelId, command.Name)
            .MapLeft(RefusalTranslation.ToException)
            .BindAsync(hotel => SaveAsync(hotel, cancellationToken));
    }

    private async Task<Either<Exception, SavedHotel>> SaveAsync(Hotel hotel, CancellationToken cancellationToken)
    {
        var added = db.Hotels.Add(hotel);
        audit.Record(new AuditEvent("hotel.added", Target: $"hotel:{hotel.Id}"));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            added.State = EntityState.Detached;
            if (await db.Hotels.AsNoTracking().AnyAsync(x => x.Id == hotel.Id, cancellationToken))
            {
                return Refusals.HotelAlreadyAdded.ToException();
            }

            throw;
        }

        return Right<Exception, SavedHotel>(new SavedHotel(db.VersionOf(hotel)));
    }
}
