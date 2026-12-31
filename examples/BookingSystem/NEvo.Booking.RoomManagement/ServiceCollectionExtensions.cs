using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Booking.Operations;
using NEvo.Booking.RoomManagement;
using NEvo.Messaging.Handling;

namespace Microsoft.Extensions.DependencyInjection;

public static class RoomManagementServiceCollectionExtensions
{
    /// <summary>
    /// Registers the handlers of RoomManagement. The host registers <see cref="RoomManagementDbContext"/>, messaging, authorization
    /// and audit.
    /// </summary>
    public static IServiceCollection AddRoomManagement(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddUserOperations<RoomManagementDbContext>();
        return services.Configure<MessageHandlerExtractorConfiguration>(options =>
        {
            options.Handlers.Add(typeof(RegisterRoomHandler));
            options.Handlers.Add(typeof(ChangeRoomHandler));
            options.Handlers.Add(typeof(DeactivateRoomHandler));
            options.Handlers.Add(typeof(GetRoomsHandler));
            options.Handlers.Add(typeof(GetRoomNamesHandler));
            options.Handlers.Add(typeof(GetMyRoomRightsHandler));
            options.Handlers.Add(typeof(AddHotelHandler));
            options.Handlers.Add(typeof(RenameHotelHandler));
            options.Handlers.Add(typeof(DeleteHotelHandler));
            options.Handlers.Add(typeof(GetHotelsHandler));
        });
    }

    /// <summary>The permissions of the module. The host composes its roles from them.</summary>
    public static NevoAuthorizationBuilder AddRoomManagementPermissions(this NevoAuthorizationBuilder builder) =>
        builder.AddPermission<ReadRooms>()
            .AddPermission<ManageRooms>()
            .AddPermission<ManageHotels>()
            .AddScopeBindings<RoomManagementBindings>();
}
