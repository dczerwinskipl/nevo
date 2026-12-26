using NEvo.Booking.Tests.Scenarios;

namespace NEvo.Booking.Tests.Services;

/// <summary>The split system with everything a test of a failure can break in Reservations.</summary>
internal sealed class ServicesFailureSystem : IAsyncDisposable
{
    public DispatchProbe Commands { get; } = new();

    public Network Network { get; } = new();

    public IdentityConnection Identity { get; } = new();

    public ServicesSystem System { get; private set; } = default!;

    public HttpClient Reception => System.Reservations(Users.ReceptionOfA);

    public static async Task<ServicesFailureSystem> StartAsync(Action<ServiceSettings>? reservations = null)
    {
        var broken = new ServicesFailureSystem();
        broken.System = await ServicesSystem.StartAsync(new(Users.All)
        {
            ConfigureReservations = settings =>
            {
                settings.Services = services =>
                {
                    broken.Commands.Use(services);
                    broken.Network.Use(services);
                    broken.Identity.Use(services);
                };
                reservations?.Invoke(settings);
            }
        });
        return broken;
    }

    public ValueTask DisposeAsync() => System.DisposeAsync();
}
