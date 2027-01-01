using NEvo.Audit.EntityFramework;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>
/// The booking system as a scenario knows it: an HTTP address per module, and users with roles. It does not know whether the
/// modules run in one host or in several.
/// </summary>
public interface IBookingSystem : IAsyncDisposable
{
    /// <summary>A client of one module that sends <paramref name="token"/> as it is; without a token for null.</summary>
    HttpClient Client(Module module, string? token);

    /// <summary>A token that the module trusts for <paramref name="user"/>, as this mode issues it.</summary>
    string Token(Module module, User user);

    /// <summary>The issuer and the audience of the tokens that <see cref="Token"/> gives for the module.</summary>
    (string Issuer, string Audience) Trusted(Module module);

    /// <summary>The services of the host that runs the module.</summary>
    IServiceProvider ServicesOf(Module module);

    /// <summary>A client of RoomManagement, signed in as <paramref name="user"/>; without a token for null.</summary>
    HttpClient RoomManagement(User? user);

    /// <summary>The audit log in which the changes of rooms are recorded.</summary>
    Task<IReadOnlyList<AuditRecord>> RoomManagementAuditAsync();

    /// <summary>A client of Availability, signed in as <paramref name="user"/>; without a token for null.</summary>
    HttpClient Availability(User? user);

    /// <summary>The audit log in which the changes of maintenance are recorded.</summary>
    Task<IReadOnlyList<AuditRecord>> AvailabilityAuditAsync();

    /// <summary>A client of Reservations, signed in as <paramref name="user"/>; without a token for null.</summary>
    HttpClient Reservations(User? user);

    /// <summary>The clock of the modules that keep time, which a test moves instead of waiting.</summary>
    TestClock Clock { get; }

    /// <summary>What a test does to the saves of the modules.</summary>
    SaveProbe Saves { get; }
}

public enum Module
{
    RoomManagement,
    Availability,
    Reservations
}

/// <summary>A user with at most one role, held in some hotels.</summary>
public sealed record User(string Name, string? Role, params Guid[] Hotels);

public static class Hotels
{
    public static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    public static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
}

public static class Users
{
    public static readonly User ManagerOfA = new("manager-a", "hotel-manager", Hotels.A);
    public static readonly User ManagerOfB = new("manager-b", "hotel-manager", Hotels.B);
    public static readonly User ManagerOfBoth = new("manager-both", "hotel-manager", Hotels.A, Hotels.B);
    public static readonly User ReceptionOfA = new("reception-a", "reception", Hotels.A);
    public static readonly User ReceptionOfB = new("reception-b", "reception", Hotels.B);
    public static readonly User PlannerOfA = new("planner-a", "maintenance-planner", Hotels.A);
    public static readonly User Nobody = new("nobody", null);

    public static IReadOnlyList<User> All { get; } = [ManagerOfA, ManagerOfB, ManagerOfBoth, ReceptionOfA, ReceptionOfB, PlannerOfA, Nobody];
}

/// <summary>
/// For a step that waits for an event: between services it arrives a moment after the change. In one host it has arrived already.
/// </summary>
public static class Eventually
{
    public static async Task HoldsAsync(Func<Task> assertion, TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(60));   // only a deadline: a loaded machine delivers late
        while (true)
        {
            try
            {
                await assertion();
                return;
            }
            catch (Exception) when (DateTime.UtcNow < until)
            {
                await Task.Delay(100);
            }
        }
    }
}
