using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Integration;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Booking.Reservations.UseCases;
using NEvo.Messaging.Handling;

namespace NEvo.Booking.Reservations;

public static class ReservationsModule
{
    /// <summary>
    /// Registers the handlers of Reservations and its clock. The host registers <see cref="ReservationsDbContext"/>, messaging,
    /// repeatable operations and authorization, says where the commands, events and queries of other modules go, and may set
    /// <see cref="ReservationOptions"/>.
    /// </summary>
    public static IServiceCollection AddReservations(this IServiceCollection services)
    {
        services.AddOptions<ReservationOptions>()
            .Validate(o => o.TimeToConfirm > TimeSpan.Zero, "The time to confirm a reservation must be positive.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddDomainEvents();
        services.AddDomainEventCheck<ReservationsDbContext>();
        services.AddReservationIntegrationEvents();
        return services.Configure<MessageHandlerExtractorConfiguration>(extractor =>
        {
            extractor.Handlers.Add(typeof(ReserveRoomHandler));
            extractor.Handlers.Add(typeof(ReserveAgainHandler));
            extractor.Handlers.Add(typeof(ChangeReservationPeriodHandler));
            extractor.Handlers.Add(typeof(WithdrawPeriodChangeHandler));
            extractor.Handlers.Add(typeof(ConfirmReservationHandler));
            extractor.Handlers.Add(typeof(CancelReservationHandler));
            extractor.Handlers.Add(typeof(GetReservationsHandler));
            extractor.Handlers.Add(typeof(GetOverdueReservationsHandler));
            extractor.Handlers.Add(typeof(GetMyReservationRightsHandler));
            extractor.Handlers.Add(typeof(FindReservationsHandler));
            extractor.Handlers.Add(typeof(GetReservationHandler));
        });
    }

    /// <summary>The permissions of the module. The host composes its roles from them.</summary>
    public static NevoAuthorizationBuilder AddReservationsPermissions(this NevoAuthorizationBuilder builder) =>
        builder.AddPermission<ReadReservations>()
            .AddPermission<ManageReservations>()
            .AddScopeBindings<ReservationsBindings>();
}
