using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Availability.Authorization;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.UseCases;
using NEvo.Core;

namespace NEvo.Booking.Availability.Persistence;

internal static class MaintenanceLookup
{
    /// <summary>The room of a maintenance, when the caller may manage maintenance there.</summary>
    public static Task<Either<Exception, Room>> LoadForMaintenanceAsync(
        this IAuthorizer authorizer, AvailabilityDbContext db, MaintenanceId maintenanceId, CancellationToken cancellationToken) =>
        authorizer.For<ManageMaintenance>().Query(db.RoomsWithClaims)
            .Where(room => room.Maintenances.Any(m => m.Id == maintenanceId))
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new MaintenanceNotFoundException(maintenanceId.Value));
}
