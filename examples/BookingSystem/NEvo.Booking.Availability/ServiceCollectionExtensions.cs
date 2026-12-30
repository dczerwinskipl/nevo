using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Booking.Availability;
using NEvo.Messaging.Handling;

namespace Microsoft.Extensions.DependencyInjection;

public static class AvailabilityServiceCollectionExtensions
{
    /// <summary>
    /// Registers the handlers of Availability and its clock. The host registers <see cref="AvailabilityDbContext"/>, messaging,
    /// authorization and audit.
    /// </summary>
    public static IServiceCollection AddAvailability(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDomainEvents();
        services.AddDomainEventCheck<AvailabilityDbContext>();
        return services.Configure<MessageHandlerExtractorConfiguration>(options =>
        {
            options.Handlers.Add(typeof(HoldRoomHandler));
            options.Handlers.Add(typeof(ConfirmClaimHandler));
            options.Handlers.Add(typeof(ReleaseHoldHandler));
            options.Handlers.Add(typeof(RoomRegisteredHandler));
            options.Handlers.Add(typeof(RoomDeactivatedHandler));
            options.Handlers.Add(typeof(ReservationCancelledHandler));
            options.Handlers.Add(typeof(PeriodGivenUpHandler));
            options.Handlers.Add(typeof(PlanMaintenanceHandler));
            options.Handlers.Add(typeof(ChangeMaintenanceHandler));
            options.Handlers.Add(typeof(CompleteMaintenanceHandler));
            options.Handlers.Add(typeof(CancelMaintenanceHandler));
            options.Handlers.Add(typeof(MaintenanceAuditTrail));
            options.Handlers.Add(typeof(GetFreeRoomsHandler));
            options.Handlers.Add(typeof(GetMyAvailabilityRightsHandler));
        });
    }

    /// <summary>The permissions of the module. The host composes its roles from them.</summary>
    public static NevoAuthorizationBuilder AddAvailabilityPermissions(this NevoAuthorizationBuilder builder) =>
        builder.AddPermission<ReadAvailability>()
            .AddPermission<ManageMaintenance>()
            .AddScopeBindings<AvailabilityBindings>();
}
