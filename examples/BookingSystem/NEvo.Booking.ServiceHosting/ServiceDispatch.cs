using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using NEvo.Authorization;
using NEvo.Messaging.Web;

namespace Microsoft.AspNetCore.Routing;

public static class BookingServiceDispatch
{
    /// <summary>
    /// <c>/internal/messages/dispatch</c>, the default of NEvo and the way in for other services. The commands of other modules
    /// carry no permission of their own, so the endpoint as a whole requires <typeparamref name="TPermission"/>, which only
    /// services hold. An event without a handler is refused, so that the sender keeps it. A proxy never publishes the path.
    /// </summary>
    public static RouteGroupBuilder MapBookingServiceDispatch<TPermission>(
        this IEndpointRouteBuilder app, Action<MessagesEndpointOptions>? configure = null)
        where TPermission : IPermissionDefinition =>
        app.MapMessagesEndpoints(options =>
        {
            options.RejectEventsWithoutHandler = true;
            configure?.Invoke(options);
        }).RequirePermission<TPermission>();
}
