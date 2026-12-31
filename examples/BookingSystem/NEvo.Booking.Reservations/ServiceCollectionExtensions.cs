using NEvo.Booking.Operations;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Booking.Reservations;
using NEvo.Messaging.Handling;

namespace Microsoft.Extensions.DependencyInjection;

public static class ReservationsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the handlers of Reservations and its clock. The host registers <see cref="ReservationsDbContext"/>, messaging and
    /// authorization, says where the commands, events and queries of other modules go, and may set <see cref="ReservationOptions"/>.
    /// </summary>
    public static IServiceCollection AddReservations(this IServiceCollection services)
    {
        services.AddOptions<ReservationOptions>()
            .Validate(o => o.TimeToConfirm > TimeSpan.Zero, "The time to confirm a reservation must be positive.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddUserOperations<ReservationsDbContext>();
        services.AddDomainEvents();
        services.AddDomainEventCheck<ReservationsDbContext>();
        services.AddReservationIntegrationEvents();
        return services.Configure<MessageHandlerExtractorConfiguration>(extractor =>
        {
            extractor.Handlers.Add(typeof(ReserveRoomHandler));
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
