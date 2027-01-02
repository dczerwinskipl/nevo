extern alias AvailabilityService;
extern alias ReservationsService;
extern alias RoomManagementService;

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit.EntityFramework;
using NEvo.Booking.Hosting;
using NEvo.Booking.ServiceHosting;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Booking.Tests.Services;

/// <summary>
/// The split system: RoomManagement, Availability and Reservations as hosts of their own on real ports, each with its own database, connected
/// over REST, and the example identity host in the test process, which issues the tokens of the services. Each service is started
/// with the launch profile of one mode: in <c>local-roles</c> the users get their roles through its configuration, beside the
/// assignments of the settings files; in <c>claims-roles</c> their tokens carry them.
/// </summary>
internal sealed class ServicesSystem : IBookingSystem
{
    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly SqliteTestDatabase _roomsDatabase = new("rooms");
    private readonly SqliteTestDatabase _availabilityDatabase = new("availability");
    private readonly SqliteTestDatabase _reservationsDatabase = new("reservations");
    private readonly IReadOnlyList<User> _users;
    private ServiceHost<RoomManagementService::Program>? _rooms;
    private ServiceHost<ReservationsService::Program>? _reservations;
    private ServiceHost<AvailabilityService::Program>? _availability;

    private ServicesSystem(ExampleIdentityHost identity, ServicesOptions options)
    {
        Identity = identity;
        Mode = options.Mode;
        _users = options.Users;
        AvailabilitySettings = new(identity) { Mode = Mode, Sqlite = options.SqlServerForAvailability is null ? _availabilityDatabase : null };
        RoomsSettings = new(identity) { Mode = Mode, Sqlite = options.SqlServerForRooms is null ? _roomsDatabase : null };
        Configure(AvailabilitySettings, options.Users, options.SqlServerForAvailability);
        Configure(RoomsSettings, options.Users, options.SqlServerForRooms);
        ReservationsSettings = new(identity) { Mode = Mode, Sqlite = options.SqlServerForReservations is null ? _reservationsDatabase : null };
        Configure(ReservationsSettings, options.Users, options.SqlServerForReservations);
        ReservationsSettings.Values["ServiceCalls:Addresses:availability"] = AvailabilitySettings.Address.ToString();
        ReservationsSettings.Values["ServiceCalls:Addresses:rooms"] = RoomsSettings.Address.ToString();
        ReservationsSettings.Values["ServiceCalls:ClientSecret"] = ExampleIdentityHost.ReservationsSecret;
        RoomsSettings.Clock = AvailabilitySettings.Clock = ReservationsSettings.Clock = Clock;
        AvailabilitySettings.Interceptors = ReservationsSettings.Interceptors = [Saves];
        RoomsSettings.Values["ServiceCalls:Addresses:availability"] = AvailabilitySettings.Address.ToString();
        RoomsSettings.Values["ServiceCalls:ClientSecret"] = ExampleIdentityHost.RoomManagementSecret;
        options.Configure?.Invoke(RoomsSettings, AvailabilitySettings);
        options.ConfigureReservations?.Invoke(ReservationsSettings);
    }

    public string Mode { get; }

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
        var system = new ServicesSystem(await ExampleIdentityHost.StartAsync(defaultTokenLimit: options.DefaultTokenRequestLimit), options);
        try
        {
            system.StartAvailability();
            system._rooms = new(system.RoomsSettings);
            system._reservations = new(system.ReservationsSettings);
        }
        catch
        {
            await system.DisposeAsync(); // a test of a host that does not start leaves nothing running
            throw;
        }

        return system;
    }

    internal ServiceHost<ReservationsService::Program> AnotherReservationsHost(params IInterceptor[] interceptors)
    {
        var settings = new ServiceSettings(Identity)
        {
            Mode = Mode, Clock = Clock, Sqlite = ReservationsSettings.Sqlite, Interceptors = interceptors
        };
        foreach (var pair in ReservationsSettings.Values)
            settings.Values.Add(pair.Key, pair.Value);
        return new(settings);
    }

    internal ServiceHost<RoomManagementService::Program> AnotherRoomsHost()
    {
        var settings = new ServiceSettings(Identity) { Mode = Mode, Clock = Clock, Sqlite = RoomsSettings.Sqlite };
        foreach (var pair in RoomsSettings.Values)
            settings.Values.Add(pair.Key, pair.Value);
        return new(settings);
    }

    public void StartAvailability() => _availability = new(AvailabilitySettings);

    public async Task StopAvailabilityAsync()
    {
        await _availability!.DisposeAsync();
        _availability = null;
    }

    /// <summary>Reservations starts again with the same database and address, and with nothing in memory.</summary>
    public async Task RestartReservationsAsync()
    {
        await _reservations!.DisposeAsync();
        _reservations = null;
        _reservations = new(ReservationsSettings);
    }

    public List<string> RoomsTables() => _roomsDatabase.Tables();

    public List<string> AvailabilityTables() => _availabilityDatabase.Tables();

    public HttpClient RoomManagement(User? user) => Of(Module.RoomManagement, user).WithClock(Clock);

    public HttpClient Availability(User? user) => Of(Module.Availability, user);

    public HttpClient Reservations(User? user) => Of(Module.Reservations, user).WithClock(Clock);

    public HttpClient Client(Module module, string? token) => module switch
    {
        Module.RoomManagement => Rooms.Client(token),
        Module.Availability => AvailabilityHost.Client(token),
        _ => ReservationsHost.Client(token)
    };

    public string Token(Module module, User user)
    {
        string[] roles = [];
        if (Mode == BookingRoleSources.ClaimsRoles)
        {
            // A user of the system may hold several roles, one entry each.
            var entries = _users.Contains(user) ? _users.Where(u => u.Name == user.Name) : [user];
            roles = [.. entries.Where(u => u.Role is not null)
                .Select(u => u.Hotels.Length == 0 ? u.Role! : $"{u.Role};hotel={string.Join(',', u.Hotels)}")];
        }

        return UserJwts.Sign(_signingKey, UserJwts.Issuer, user.Name, roles, Trusted(module).Audience);
    }

    public (string Issuer, string Audience) Trusted(Module module) => (UserJwts.Issuer, module switch
    {
        Module.RoomManagement => "http://localhost:7211",
        Module.Availability => "http://localhost:7212",
        _ => "http://localhost:7213"
    });

    public IServiceProvider ServicesOf(Module module) => module switch
    {
        Module.RoomManagement => Rooms.Services,
        Module.Availability => AvailabilityHost.Services,
        _ => ReservationsHost.Services
    };

    private HttpClient Of(Module module, User? user) => Client(module, user is null ? null : Token(module, user));

    public List<string> ReservationsTables() => _reservationsDatabase.Tables();

    public Task<IReadOnlyList<AuditRecord>> RoomManagementAuditAsync() => AuditAsync(Rooms.Services);

    public Task<IReadOnlyList<AuditRecord>> AvailabilityAuditAsync() => AuditAsync(AvailabilityHost.Services);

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

        var index = 10;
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
    public string Mode { get; init; } = BookingRoleSources.LocalRoles;

    public string? SqlServerForRooms { get; init; }

    public string? SqlServerForAvailability { get; init; }

    public string? SqlServerForReservations { get; init; }

    public Action<ServiceSettings>? ConfigureReservations { get; init; }

    /// <summary>True when the identity host limits token requests as a deployment does.</summary>
    public bool DefaultTokenRequestLimit { get; init; }

    /// <summary>Changes the settings of RoomManagement and of Availability before they start.</summary>
    public Action<ServiceSettings, ServiceSettings>? Configure { get; init; }
}
