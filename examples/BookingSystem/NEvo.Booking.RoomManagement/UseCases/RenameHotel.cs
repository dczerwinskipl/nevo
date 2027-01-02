using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Operations;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement.UseCases;

[RequirePermission<ManageHotels>]
public sealed record RenameHotel(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] string Name,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedHotel>, IRepeatableMessage;

[Audited("hotels.rename")]
public sealed class RenameHotelHandler(RoomManagementDbContext db, IAuditLog audit)
    : ICommandHandler<RenameHotel, SavedHotel>
{
    public async Task<Either<Exception, SavedHotel>> HandleAsync(
        RenameHotel command, IMessageContext context, CancellationToken cancellationToken)
    {
        var hotel = await db.Hotels.SingleOrDefaultAsync(x => x.Id == command.HotelId, cancellationToken);
        if (hotel is null)
        {
            return new HotelNotFoundException(command.HotelId);
        }

        return await db.RequireVersion(hotel, command.Version)
            .Bind(current => current.Rename(command.Name).MapLeft(RefusalTranslation.ToException))
            .BindAsync(async _ =>
            {
                audit.Record(new AuditEvent("hotel.renamed", Target: $"hotel:{hotel.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, SavedHotel>(new SavedHotel(db.VersionOf(hotel)));
            });
    }
}
