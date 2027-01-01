using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Booking.Availability.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.Availability.UseCases;

/// <summary>What the caller may do in Availability. No permission is needed: nobody can ask about somebody else.</summary>
public sealed record GetMyAvailabilityRights : Query<MyAvailabilityRights>;

/// <param name="Rights">One for each permission that the caller has somewhere.</param>
public sealed record MyAvailabilityRights(IReadOnlyList<AvailabilityRight> Rights);

/// <param name="Hotels">Empty when the right is for all hotels.</param>
public sealed record AvailabilityRight(string Permission, bool AllHotels, IReadOnlyList<Guid> Hotels);

public sealed class GetMyAvailabilityRightsHandler(IAuthorizer authorizer)
    : IQueryHandler<GetMyAvailabilityRights, MyAvailabilityRights>
{
    public Task<Either<Exception, MyAvailabilityRights>> HandleAsync(
        GetMyAvailabilityRights query, IMessageContext context, CancellationToken cancellationToken) =>
        GrantsAsync<ReadAvailability>(cancellationToken)
            .BindAsync(read => GrantsAsync<ManageMaintenance>(cancellationToken)
                .MapAsync(manage => new MyAvailabilityRights(
                    [.. read.Concat(manage).GroupBy(grant => grant.Permission).Select(ToRight)])));

    private Task<Either<Exception, IReadOnlyList<Grant>>> GrantsAsync<TPermission>(CancellationToken cancellationToken)
        where TPermission : IPermissionDefinition =>
        authorizer.For<TPermission>().GetAccessAsync(cancellationToken)
            .BindAsync(access => access.GetGrantsAsync(cancellationToken));

    private static AvailabilityRight ToRight(IGrouping<PermissionId, Grant> grants)
    {
        var hotels = grants.Select(grant => grant.Constraints[HotelScope.Hotel.Id]).ToList();
        var allHotels = hotels.Any(constraint => constraint is ScopeConstraint.Unrestricted);
        return new AvailabilityRight(grants.Key.Value, allHotels, allHotels
            ? []
            : [.. hotels.OfType<ScopeConstraint.Values>().SelectMany(values => values.Items).Select(Guid.Parse).Distinct().Order()]);
    }
}
