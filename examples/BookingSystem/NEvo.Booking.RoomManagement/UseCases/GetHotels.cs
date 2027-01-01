using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.RoomManagement.UseCases;

/// <summary>The names of the hotels in which the caller may read rooms. A hotel that is not in the list has no name.</summary>
[RequirePermission<ReadRooms>]
public sealed record GetHotels(int Skip = 0, int Take = 20) : Query<HotelPage>;

public sealed record HotelDto(Guid HotelId, string Name, Guid Version);

public sealed record HotelPage(IReadOnlyList<HotelDto> Items, int Total);

public sealed class GetHotelsHandler(IAuthorizer authorizer, RoomManagementDbContext db) : IQueryHandler<GetHotels, HotelPage>
{
    private const int MaxTake = 100;

    public Task<Either<Exception, HotelPage>> HandleAsync(
        GetHotels query, IMessageContext context, CancellationToken cancellationToken)
    {
        var visible = authorizer.For<ReadRooms>().Query(db.Hotels);

        return visible
            .OrderBy(hotel => hotel.Name)
            .ThenBy(hotel => hotel.Id)
            .Skip(Math.Max(query.Skip, 0))
            .Take(Math.Clamp(query.Take, 0, MaxTake))
            .Select(hotel => new HotelDto(hotel.Id, hotel.Name, EF.Property<Guid>(hotel, "Version")))
            .ToListAsync(cancellationToken)
            .BindAsync(items => visible.CountAsync(cancellationToken)
                .MapAsync(total => new HotelPage(items, total)));
    }
}
