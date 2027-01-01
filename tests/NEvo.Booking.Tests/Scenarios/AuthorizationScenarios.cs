using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Authorization;
using NEvo.Booking.Availability.Persistence;
using RoomId = NEvo.Booking.Availability.Domain.RoomId;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>
/// What every mode grants and refuses, over HTTP against hosts started with the launch profiles of the mode and validating real
/// JWTs. Each mode derives a class and starts the system. What the roles give in each hotel is in the scenarios of the modules,
/// which run in every mode too.
/// </summary>
public abstract class AuthorizationScenarios : IAsyncLifetime
{
    private static readonly Days Stay = new(10, 15);

    private static readonly (Module Module, string Path)[] Lists =
    [
        (Module.RoomManagement, "/api/room-management/rooms"),
        (Module.Availability, "/api/availability/free-rooms?start=2030-03-10&end=2030-03-15"),
        (Module.Reservations, "/api/reservations")
    ];

    protected static readonly User Administrator = new("second-administrator", "iam-administrator");

    // One user with two roles: reception of hotel A, manager of hotel B.
    private static readonly User ReceptionInA = new("reception-a-manager-b", "reception", Hotels.A);
    private static readonly User ManagerInB = new("reception-a-manager-b", "hotel-manager", Hotels.B);

    // Both roles give some rights in hotel B.
    private static readonly User ReceptionInAAndB = new("reception-a-b-manager-b", "reception", Hotels.A, Hotels.B);
    private static readonly User AlsoManagerInB = new("reception-a-b-manager-b", "hotel-manager", Hotels.B);

    private protected static readonly (Module Module, string Path)[] MyRights =
    [
        (Module.RoomManagement, "/api/room-management/my-rights"),
        (Module.Availability, "/api/availability/my-rights"),
        (Module.Reservations, "/api/reservations/my-rights")
    ];

    protected IBookingSystem System { get; private set; } = default!;

    protected abstract Task<IBookingSystem> StartAsync(IReadOnlyList<User> users);

    public async Task InitializeAsync() => System = await StartAsync(
        [.. Users.All, Administrator, ReceptionInA, ManagerInB, ReceptionInAAndB, AlsoManagerInB]);

    public async Task DisposeAsync() => await System.DisposeAsync();

    [Fact]
    public async Task Api_MissingUnsignedOrForeignToken_Is401()
    {
        // Arrange
        string[] roles = [$"hotel-manager;hotel={Hotels.A}"];
        var foreignKey = RandomNumberGenerator.GetBytes(32);

        // Act & Assert
        foreach (var (module, path) in Lists)
        {
            var (issuer, audience) = System.Trusted(module);
            string?[] tokens =
            [
                null,
                "not-a-token",
                UserJwts.Sign(foreignKey, issuer, Users.ManagerOfA.Name, roles, audience),
                UserJwts.Sign([], issuer, Users.ManagerOfA.Name, roles, audience, unsigned: true),
                // The issuer only selects how the token is validated.
                UserJwts.Sign(foreignKey, ExampleIdentityHost.Issuer, Users.ManagerOfA.Name, roles, ExampleIdentityHost.Audience),
                UserJwts.UnsignedWithANullIssuer(Users.ManagerOfA.Name, audience)
            ];

            foreach (var token in tokens)
            {
                (await System.Client(module, token).GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{module}: {token}");
            }
        }
    }

    [Fact]
    public async Task MyRights_OfOneRole_AreThoseOfTheModuleInItsHotel()
    {
        // Act & Assert
        await ShouldHaveRightsAsync(Users.ManagerOfA, Module.RoomManagement,
            In("rooms.read", Hotels.A), In("rooms.manage", Hotels.A), In("hotels.manage", Hotels.A));
        await ShouldHaveRightsAsync(Users.ManagerOfA, Module.Availability,
            In("availability.read", Hotels.A), In("maintenance.manage", Hotels.A));
        await ShouldHaveRightsAsync(Users.ManagerOfA, Module.Reservations,
            In("reservations.read", Hotels.A), In("reservations.manage", Hotels.A));
    }

    [Fact]
    public async Task MyRights_OfTwoRolesInTwoHotels_ArePutTogether()
    {
        // Act & Assert
        await ShouldHaveRightsAsync(ReceptionInA, Module.RoomManagement,
            In("rooms.read", Hotels.A, Hotels.B), In("rooms.manage", Hotels.B), In("hotels.manage", Hotels.B));
        await ShouldHaveRightsAsync(ReceptionInA, Module.Availability,
            In("availability.read", Hotels.A, Hotels.B), In("maintenance.manage", Hotels.B));
        await ShouldHaveRightsAsync(ReceptionInA, Module.Reservations,
            In("reservations.read", Hotels.A, Hotels.B), In("reservations.manage", Hotels.A, Hotels.B));
    }

    [Fact]
    public async Task MyRights_TwoRolesGivingOneRight_NameTheHotelOnce()
    {
        // Act & Assert
        await ShouldHaveRightsAsync(ReceptionInAAndB, Module.RoomManagement,
            In("rooms.read", Hotels.A, Hotels.B), In("rooms.manage", Hotels.B), In("hotels.manage", Hotels.B));
        await ShouldHaveRightsAsync(ReceptionInAAndB, Module.Reservations,
            In("reservations.read", Hotels.A, Hotels.B), In("reservations.manage", Hotels.A, Hotels.B));
    }

    [Fact]
    public async Task MyRights_WithoutARightInTheModule_AreEmpty()
    {
        // Act & Assert
        foreach (var (module, path) in MyRights)
        {
            await ShouldHaveNoRightsAsync(System.Client(module, System.Token(module, Users.Nobody)), path);
        }

        await ShouldHaveNoRightsAsync(System.Reservations(Users.PlannerOfA), "/api/reservations/my-rights");
    }

    [Fact]
    public async Task MyRights_WithoutAToken_Are401()
    {
        // Act & Assert
        foreach (var (module, path) in MyRights)
        {
            (await System.Client(module, null).GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{module}");
        }
    }

    private protected sealed record RightView(string Permission, bool AllHotels, Guid[] Hotels);

    private protected sealed record RightsView(RightView[] Rights);

    private static RightView In(string permission, params Guid[] hotels) => new(permission, false, hotels);

    private protected static async Task<RightView[]> RightsAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        await response.ShouldBeOkAsync();
        return (await response.Content.ReadFromJsonAsync<RightsView>())!.Rights;
    }

    private protected static async Task ShouldHaveNoRightsAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        await response.ShouldBeOkAsync();
        (await response.Content.ReadAsStringAsync()).Should().Be("""{"rights":[]}""", path);
    }

    private async Task ShouldHaveRightsAsync(User user, Module module, params RightView[] expected)
    {
        var path = MyRights.Single(address => address.Module == module).Path;
        var client = System.Client(module, System.Token(module, user));
        (await RightsAsync(client, path)).Should().BeEquivalentTo(expected, options => options.WithStrictOrdering(), $"{user.Name}: {module}");
    }

    [Fact]
    public async Task Api_ClientHeaderClaimingARole_IsStillForbidden()
    {
        // Act & Assert
        foreach (var (module, path) in Lists)
        {
            var client = System.Client(module, System.Token(module, Users.Nobody));
            client.DefaultRequestHeaders.Add("role", $"hotel-manager;hotel={Hotels.A}");
            client.DefaultRequestHeaders.Add("X-Roles", "hotel-manager");
            client.DefaultRequestHeaders.Add("user-context", "{\"roles\":[\"hotel-manager\"]}");

            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{module}");
        }
    }

    [Fact]
    public async Task Api_AdministratorRole_GivesNoBusinessAccess()
    {
        // Act & Assert
        foreach (var (module, path) in Lists)
        {
            (await System.Client(module, System.Token(module, Administrator)).GetAsync(path))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{module}");
        }

        (await System.RoomManagement(Administrator).RegisterAsync(Guid.NewGuid(), Hotels.A, "101"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await System.Reservations(Administrator).ReserveAsync(Guid.NewGuid(), Hotels.A, Guid.NewGuid(), Stay))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ChangeRoom_ReadableButNotChangeable_IsForbiddenForItsHotelAndNotFoundInOwnHotel()
    {
        // Arrange
        var user = System.RoomManagement(ReceptionInA);
        var ofA = await System.RoomManagement(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        await user.RegisteredAsync(Hotels.B, "201");

        // Act & Assert
        (await user.RoomsAsync()).Total.Should().Be(2);
        (await user.ChangeAsync(ofA, "Suite", hotelId: Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await user.DeactivateAsync(ofA, hotelId: Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await user.ChangeAsync(ofA, "Suite", hotelId: Hotels.B)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await user.DeactivateAsync(ofA, hotelId: Hotels.B)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await user.RegisterAsync(Guid.NewGuid(), Hotels.A, "102")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await user.RoomsAsync($"?hotelId={Hotels.A}")).Items.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new RoomView(ofA, Hotels.A, "101", 2, "Active"), o => o.Excluding(r => r.Version));
    }

    /// <summary>A condition of one permission: a deactivated room is not among the rooms read for the free ones.</summary>
    [Fact]
    public async Task Permission_WithACondition_AppliesToTheListAndToOneObjectAlike()
    {
        // Arrange
        var manager = System.RoomManagement(Users.ManagerOfA);
        var active = await manager.RegisteredAsync(Hotels.A, "101");
        var inactive = await manager.RegisteredAsync(Hotels.A, "102");
        await (await manager.DeactivateAsync(inactive)).ShouldBeOkAsync();

        // Act & Assert
        await Eventually.HoldsAsync(async () =>
        {
            await using var scope = System.ServicesOf(Module.Availability).CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>();
            var rooms = await db.Rooms.AsNoTracking().ToListAsync();
            rooms.Should().HaveCount(2).And.ContainSingle(room => room.Id == new RoomId(inactive) && !room.IsActive);

            var claims = new Claim("role", $"reception;hotel={Hotels.A}");
            using var identity = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(
                new Principal(PrincipalKind.User, Users.ReceptionOfA.Name),
                new ClaimsPrincipal(new ClaimsIdentity([claims], "test"))));
            var permission = scope.ServiceProvider.GetRequiredService<IAuthorizer>().For<ReadAvailability>();
            var listed = await permission.Query(db.Rooms).AsNoTracking().Select(room => room.Id).ToListAsync(CancellationToken.None);

            listed.Match(value => value, error => throw error).Should().Equal(new RoomId(active));
            foreach (var room in rooms)
            {
                (await permission.IsAllowedAsync(room, CancellationToken.None)).Match(value => value, error => throw error)
                    .Should().Be(room.Id == new RoomId(active));
            }
        });
    }
}
