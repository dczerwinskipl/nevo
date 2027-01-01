using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>What the caller may do in Reservations. No permission is needed: nobody can ask about somebody else.</summary>
public sealed record GetMyReservationRights : Query<MyReservationRights>;

/// <param name="Rights">One for each permission that the caller has somewhere.</param>
public sealed record MyReservationRights(IReadOnlyList<ReservationRight> Rights);

/// <param name="Hotels">Empty when the right is for all hotels.</param>
public sealed record ReservationRight(string Permission, bool AllHotels, IReadOnlyList<Guid> Hotels);

public sealed class GetMyReservationRightsHandler(IAuthorizer authorizer)
    : IQueryHandler<GetMyReservationRights, MyReservationRights>
{
    public Task<Either<Exception, MyReservationRights>> HandleAsync(
        GetMyReservationRights query, IMessageContext context, CancellationToken cancellationToken) =>
        GrantsAsync<ReadReservations>(cancellationToken)
            .BindAsync(read => GrantsAsync<ManageReservations>(cancellationToken)
                .MapAsync(manage => new MyReservationRights(
                    [.. read.Concat(manage).GroupBy(grant => grant.Permission).Select(ToRight)])));

    private Task<Either<Exception, IReadOnlyList<Grant>>> GrantsAsync<TPermission>(CancellationToken cancellationToken)
        where TPermission : IPermissionDefinition =>
        authorizer.For<TPermission>().GetAccessAsync(cancellationToken)
            .BindAsync(access => access.GetGrantsAsync(cancellationToken));

    private static ReservationRight ToRight(IGrouping<PermissionId, Grant> grants)
    {
        var hotels = grants.Select(grant => grant.Constraints[HotelScope.Hotel.Id]).ToList();
        var allHotels = hotels.Any(constraint => constraint is ScopeConstraint.Unrestricted);
        return new ReservationRight(grants.Key.Value, allHotels, allHotels
            ? []
            : [.. hotels.OfType<ScopeConstraint.Values>().SelectMany(values => values.Items).Select(Guid.Parse).Distinct().Order()]);
    }
}
