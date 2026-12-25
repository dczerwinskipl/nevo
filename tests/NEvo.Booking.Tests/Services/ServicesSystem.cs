extern alias AvailabilityService;
extern alias ReservationsService;
extern alias RoomManagementService;

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit.EntityFramework;
using NEvo.Booking.Hosting;
using NEvo.Booking.ServiceHosting;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Booking.Tests.Services;

/// <summary>
/// The split system: RoomManagement, Availability and Reservations as hosts of their own on real ports, each with its own database, connected
/// over REST, and the example identity host in the test process, which issues the tokens of the services. Users get their roles
/// through the <c>local-roles</c> configuration of each service.
/// </summary>
internal sealed class ServicesSystem : IBookingSystem
{
    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly SqliteTestDatabase _roomsDatabase = new("rooms");
    private readonly SqliteTestDatabase _availabilityDatabase = new("availability");
    private readonly SqliteTestDatabase _reservationsDatabase = new("reservations");
    private ServiceHost<RoomManagementService::Program>? _rooms;
    private ServiceHost<ReservationsService::Program>? _reservations;
    private ServiceHost<AvailabilityService::Program>? _availability;

    private ServicesSystem(ExampleIdentityHost identity, ServicesOptions options)
    {
        Identity = identity;
        AvailabilitySettings = new(identity) { Sqlite = options.SqlServerForAvailability is null ? _availabilityDatabase : null };
        RoomsSettings = new(identity) { Sqlite = options.SqlServerForRooms is null ? _roomsDatabase : null };
        Configure(AvailabilitySettings, options.Users, options.SqlServerForAvailability);
        Configure(RoomsSettings, options.Users, options.SqlServerForRooms);
        ReservationsSettings = new(identity) { Sqlite = options.SqlServerForReservations is null ? _reservationsDatabase : null };
        Configure(ReservationsSettings, options.Users, options.SqlServerForReservations);
        ReservationsSettings.Values["ServiceCalls:Addresses:availability"] = AvailabilitySettings.Address.ToString();
        ReservationsSettings.Values["ServiceCalls:Addresses:rooms"] = RoomsSettings.Address.ToString();
        ReservationsSettings.Values["ServiceCalls:ClientSecret"] = ExampleIdentityHost.ReservationsSecret;
        AvailabilitySettings.Clock = ReservationsSettings.Clock = Clock;
        AvailabilitySettings.Interceptors = ReservationsSettings.Interceptors = [Saves];
        RoomsSettings.Values["ServiceCalls:Addresses:availability"] = AvailabilitySettings.Address.ToString();
        RoomsSettings.Values["ServiceCalls:ClientSecret"] = ExampleIdentityHost.RoomManagementSecret;
        options.Configure?.Invoke(RoomsSettings, AvailabilitySettings);
        options.ConfigureReservations?.Invoke(ReservationsSettings);
    }

    public TestClock Clock { get; } = new();

    public SaveProbe Saves { get; } = new();

    public ExampleIdentityHost Identity { get; }

    public ServiceSettings RoomsSettings { get; }

    public ServiceSettings AvailabilitySettings { get; }

    public ServiceSettings ReservationsSettings { get; }

    public ServiceHost<RoomManagementService::Program> Rooms => _rooms!;

    public ServiceHost<AvailabilityService::Program> AvailabilityHost => _availability!;

    public ServiceHost<ReservationsService::Program> ReservationsHost => _reservations!;

    public static async Task<ServicesSystem> StartAsync(ServicesOptions options)
    {
        var system = new ServicesSystem(await ExampleIdentityHost.StartAsync(), options);
        system.StartAvailability();
        system._rooms = new(system.RoomsSettings);
        system._reservations = new(system.ReservationsSettings);
        return system;
    }

    public void StartAvailability() => _availability = new(AvailabilitySettings);

    public async Task StopAvailabilityAsync()
    {
        await _availability!.DisposeAsync();
        _availability = null;
    }

    public List<string> RoomsTables() => _roomsDatabase.Tables();

    public List<string> AvailabilityTables() => _availabilityDatabase.Tables();

    public HttpClient RoomManagement(User? user) => Rooms.Client(TokenOf(user, "http://localhost:7211"));

    public HttpClient Availability(User? user) => AvailabilityHost.Client(TokenOf(user, "http://localhost:7212"));

    public HttpClient Reservations(User? user) => ReservationsHost.Client(TokenOf(user, "http://localhost:7213"));

    public List<string> ReservationsTables() => _reservationsDatabase.Tables();

    public Task<IReadOnlyList<AuditRecord>> RoomManagementAuditAsync() => AuditAsync(Rooms.Services);

    public Task<IReadOnlyList<AuditRecord>> AvailabilityAuditAsync() => AuditAsync(AvailabilityHost.Services);

    /// <summary>A token as <c>dotnet user-jwts</c> issues it for one of the services.</summary>
    public string? TokenOf(User? user, string audience) =>
        user is null ? null : UserJwts.Sign(_signingKey, UserJwts.Issuer, user.Name, [], audience);

    /// <summary>The events of RoomManagement and how far their delivery is.</summary>
    public async Task<List<OutboxMessage>> RoomsOutboxAsync()
    {
        await using var scope = Rooms.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MessagingDbContext>().OutboxMessages.AsNoTracking().ToListAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_reservations is not null)
            await _reservations.DisposeAsync();
        if (_rooms is not null)
            await _rooms.DisposeAsync();
        if (_availability is not null)
            await _availability.DisposeAsync();
        await Identity.DisposeAsync();
        _roomsDatabase.Dispose();
        _availabilityDatabase.Dispose();
        _reservationsDatabase.Dispose();
    }

    private void Configure(ServiceSettings settings, IReadOnlyList<User> users, string? sqlServer)
    {
        var values = settings.Values;
        values["ConnectionStrings:BookingSql"] = sqlServer ?? "Server=unused;Database=unused";
        values["Authentication:Schemes:Bearer:SigningKeys:0:Issuer"] = UserJwts.Issuer;
        values["Authentication:Schemes:Bearer:SigningKeys:0:Value"] = Convert.ToBase64String(_signingKey);
        values["Authentication:Schemes:Bearer:SigningKeys:0:Length"] = "32";

        var index = 0;
        foreach (var user in users.Where(u => u.Role is not null))
        {
            var assignment = $"Authorization:LocalRoles:Assignments:{index++}";
            values[$"{assignment}:Principal"] = $"user:{user.Name}";
            values[$"{assignment}:Role"] = user.Role;
            for (var i = 0; i < user.Hotels.Length; i++)
                values[$"{assignment}:Scope:hotel:{i}"] = user.Hotels[i].ToString();
        }
    }

    private static async Task<IReadOnlyList<AuditRecord>> AuditAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var records = await scope.ServiceProvider.GetRequiredService<AuditDbContext>().AuditRecords().ToListAsync();
        return records.OrderBy(r => r.RecordedAt).ToList();
    }
}

internal sealed record ServicesOptions(IReadOnlyList<User> Users)
{
    public string? SqlServerForRooms { get; init; }

    public string? SqlServerForAvailability { get; init; }

    public string? SqlServerForReservations { get; init; }

    public Action<ServiceSettings>? ConfigureReservations { get; init; }

    /// <summary>Changes the settings of RoomManagement and of Availability before they start.</summary>
    public Action<ServiceSettings, ServiceSettings>? Configure { get; init; }
}
