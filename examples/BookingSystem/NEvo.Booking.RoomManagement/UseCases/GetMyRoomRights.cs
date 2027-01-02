using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.RoomManagement.UseCases;

/// <summary>What the caller may do in RoomManagement. No permission is needed: nobody can ask about somebody else.</summary>
public sealed record GetMyRoomRights : Query<MyRoomRights>;

/// <param name="Rights">One for each permission that the caller has somewhere.</param>
public sealed record MyRoomRights(IReadOnlyList<RoomRight> Rights);

/// <param name="Hotels">Empty when the right is for all hotels.</param>
public sealed record RoomRight(string Permission, bool AllHotels, IReadOnlyList<Guid> Hotels);

public sealed class GetMyRoomRightsHandler(IAuthorizer authorizer) : IQueryHandler<GetMyRoomRights, MyRoomRights>
{
    public Task<Either<Exception, MyRoomRights>> HandleAsync(
        GetMyRoomRights query, IMessageContext context, CancellationToken cancellationToken) =>
        GrantsAsync<ReadRooms>(cancellationToken)
            .BindAsync(read => GrantsAsync<ManageRooms>(cancellationToken)
                .BindAsync(manage => GrantsAsync<ManageHotels>(cancellationToken)
                    .MapAsync(hotels => new MyRoomRights(
                        [.. read.Concat(manage).Concat(hotels).GroupBy(grant => grant.Permission).Select(ToRight)]))));

    private Task<Either<Exception, IReadOnlyList<Grant>>> GrantsAsync<TPermission>(CancellationToken cancellationToken)
        where TPermission : IPermissionDefinition =>
        authorizer.For<TPermission>().GetAccessAsync(cancellationToken)
            .BindAsync(access => access.GetGrantsAsync(cancellationToken));

    private static RoomRight ToRight(IGrouping<PermissionId, Grant> grants)
    {
        var hotels = grants.Select(grant => grant.Constraints[HotelScope.Hotel.Id]).ToList();
        var allHotels = hotels.Any(constraint => constraint is ScopeConstraint.Unrestricted);
        return new RoomRight(grants.Key.Value, allHotels, allHotels
            ? []
            : [.. hotels.OfType<ScopeConstraint.Values>().SelectMany(values => values.Items).Select(Guid.Parse).Distinct().Order()]);
    }
}
