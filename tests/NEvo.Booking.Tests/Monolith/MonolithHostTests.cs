using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>What only this setup shows: messages of RoomManagement for other modules, and how the host is composed.</summary>
public sealed class MonolithHostTests
{
    [Fact]
    public async Task RoomEvents_RegisteredAndDeactivatedRoom_ReachOtherModules()
    {
        // Arrange
        var subscriber = new Subscriber();
        await using var system = Start(subscriber);
        var manager = system.ClientOf(Users.ManagerOfA);

        // Act
        var roomId = await manager.RegisteredAsync(Hotels.A, "101");
        await (await manager.ChangeAsync(roomId, "Suite")).ShouldBeOkAsync();
        await (await manager.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await (await manager.DeactivateAsync(roomId)).ShouldBeRefusedAsync("room.inactive");

        // Assert
        await Eventually.HoldsAsync(() =>
        {
            subscriber.Events.Should().HaveCount(2);
            subscriber.Events.OfType<RoomRegistered>().Single().Should().BeEquivalentTo(new { RoomId = roomId, HotelId = Hotels.A });
            subscriber.Events.OfType<RoomDeactivated>().Single().Should().BeEquivalentTo(new { RoomId = roomId, HotelId = Hotels.A });
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task RegisterRoom_AnotherModuleFailing_DoesNotStoreTheRoom()
    {
        // Arrange
        var subscriber = new Subscriber { Failure = new InvalidOperationException("The other module fails.") };
        await using var system = Start(subscriber);
        var manager = system.ClientOf(Users.ManagerOfA);

        // Act
        var response = await manager.RegisterAsync(Guid.NewGuid(), Hotels.A, "101");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await manager.RoomsAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task GetRoomNames_FromAnotherModule_NeedsNoPermission()
    {
        // Arrange
        await using var system = new MonolithSystem(Users.All);
        var manager = system.ClientOf(Users.ManagerOfA);
        var first = await manager.RegisteredAsync(Hotels.A, "101");
        var second = await manager.RegisteredAsync(Hotels.A, "102");

        // Act
        await using var scope = system.Services.CreateAsyncScope();
        var names = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>()
            .DispatchAsync(new GetRoomNames([first, second, Guid.NewGuid()]), CancellationToken.None);

        // Assert
        names.Match(value => value, error => throw error)
            .Should().BeEquivalentTo([new RoomName(first, "101"), new RoomName(second, "102")]);
    }

    [Fact]
    public async Task Host_Started_IsHealthyWithSwaggerAndNoInboxOrOutbox()
    {
        // Arrange
        await using var system = new MonolithSystem(Users.All);
        var client = system.ClientOf(null);

        // Act
        await (await client.GetAsync("/health")).ShouldBeOkAsync();
        var swagger = await client.GetStringAsync("/api/swagger/v1/swagger.json");

        // Assert
        swagger.Should().Contain("/api/room-management/rooms/deactivate").And.Contain("/api/availability/maintenance/cancel")
            .And.Contain("/api/availability/free-rooms").And.Contain("/api/reservations/withdraw-change").And.Contain("/api/iam/assignments")
            .And.Contain("Bearer").And.Contain("https://localhost:7204/connect/authorize");
        // The commands of other modules have no endpoint.
        JsonDocument.Parse(swagger).RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name)
            .Should().NotContain(p => p.Contains("hold", StringComparison.OrdinalIgnoreCase) || p.Contains("claim", StringComparison.OrdinalIgnoreCase)
                                      || p.Contains("dispatch", StringComparison.OrdinalIgnoreCase));
        system.SqliteTables().Should().BeEquivalentTo(
            "Rooms", "KnownRooms", "Claims", "Maintenances", "Reservations",
            "Operations", "Hotels", "audit_records");
    }

    [Fact]
    public async Task Operations_SameUserLosingRightAfterCompletion_GetsForbiddenWithoutLeakingReplay()
    {
        await using var system = new MonolithSystem(Users.All);
        var roomId = await system.ARoomAsync();
        var reception = system.Reservations(Users.ReceptionOfA);
        var operationId = Guid.CreateVersion7();
        var reservationId = Guid.NewGuid();
        var stay = new Days(10, 15);
        Task<HttpResponseMessage> Send() => reception.PostAsJsonAsync("/api/reservations",
            new { roomId, reservationId, hotelId = Hotels.A, operationId, stay.Start, stay.End });

        await (await Send()).ShouldBeOkAsync();

        var admin = ExecutionIdentity.For(new Principal(PrincipalKind.User, "admin"), new ClaimsPrincipal(new ClaimsIdentity("test")));
        await using var scope = system.Services.CreateAsyncScope();
        using var frame = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(admin);
        var queries = scope.ServiceProvider.GetRequiredService<IQueryDispatcher>();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        var access = (await queries.DispatchAsync(new GetSubjectAccess(new SubjectRef("user", Users.ReceptionOfA.Name)), CancellationToken.None))
            .Match(value => value, error => throw error);
        foreach (var assignment in access.Assignments)
            (await commands.DispatchAsync(new RevokeAssignment(assignment.AssignmentId), CancellationToken.None)).IfLeft(error => throw error);

        var replay = await Send();
        replay.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await replay.Content.ReadAsStringAsync()).Should().NotContain("replayed").And.NotContain("version");
    }

    [Fact]
    public async Task RoomManagement_SameUserLosingRightAfterChangeOrDeletion_RefusesWithoutLeakingReplay()
    {
        var managerOfBoth = new User("manager-both", "hotel-manager", Hotels.A, Hotels.B);
        await using var system = new MonolithSystem([.. Users.All, managerOfBoth]);
        var client = system.RoomManagement(managerOfBoth);

        // Complete a room change and a hotel deletion in Hotel A.
        var roomId = await client.RegisteredAsync(Hotels.A, "101");
        var roomVersion = (await client.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version;
        var changeOpId = Guid.CreateVersion7();
        Task<HttpResponseMessage> ChangeRoom() => client.PostAsJsonAsync("/api/room-management/rooms/change",
            new { hotelId = Hotels.A, roomId, name = "Suite", capacity = 3, operationId = changeOpId, version = roomVersion });
        await (await ChangeRoom()).ShouldBeOkAsync();

        await (await client.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        // Use a second hotel with no rooms for deletion replay testing.
        var emptyHotel = Guid.NewGuid();
        await AssignHotelManagerAsync(system, managerOfBoth.Name, emptyHotel);

        await (await client.AddHotelAsync(emptyHotel, "Temporary")).ShouldBeOkAsync();
        var hotelVersion = (await client.HotelsAsync()).Items.Single(h => h.HotelId == emptyHotel).Version;
        var deleteOpId = Guid.CreateVersion7();
        Task<HttpResponseMessage> DeleteHotel() => client.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { hotelId = emptyHotel, operationId = deleteOpId, version = hotelVersion });
        await (await DeleteHotel()).ShouldBeOkAsync();

        // Revoke all assignments for Hotel A and emptyHotel, leaving only Hotel B so the user still has ManageHotels/ManageRooms in B.
        await RevokeAllRolesAsync(system, managerOfBoth.Name);
        await AssignHotelManagerAsync(system, managerOfBoth.Name, Hotels.B);
        var deniedAuditBefore = (await system.RoomManagementAuditAsync()).Count(r => r.Outcome == NEvo.Audit.AuditOutcome.Denied);

        // Replaying either completed operation in lost scope returns 403 without leaking replay or version, and writes Denied audit records (T42).
        var changeReplay = await ChangeRoom();
        changeReplay.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await changeReplay.Content.ReadAsStringAsync()).Should().NotContain("replayed").And.NotContain("version");

        var deleteReplay = await DeleteHotel();
        deleteReplay.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await deleteReplay.Content.ReadAsStringAsync()).Should().NotContain("replayed").And.NotContain("version");

        var deniedAfter = (await system.RoomManagementAuditAsync()).Where(r => r.Outcome == NEvo.Audit.AuditOutcome.Denied).ToList();
        deniedAfter.Count.Should().Be(deniedAuditBefore + 2);
    }

    private static async Task AssignHotelManagerAsync(MonolithSystem system, string userName, Guid hotelId)
    {
        var admin = ExecutionIdentity.For(new Principal(PrincipalKind.User, "admin"), new ClaimsPrincipal(new ClaimsIdentity("test")));
        await using var scope = system.Services.CreateAsyncScope();
        using var frame = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(admin);
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        var scopeDto = new ScopeDto(new Dictionary<string, ScopeValueDto> { ["hotel"] = ScopeValueDto.Of([hotelId.ToString()]) });
        (await commands.DispatchAsync(new AssignRole(new SubjectRef("user", userName), "hotel-manager", scopeDto, null), CancellationToken.None))
            .IfLeft(error => throw error);
    }

    private static async Task RevokeAllRolesAsync(MonolithSystem system, string userName)
    {
        var admin = ExecutionIdentity.For(new Principal(PrincipalKind.User, "admin"), new ClaimsPrincipal(new ClaimsIdentity("test")));
        await using var scope = system.Services.CreateAsyncScope();
        using var frame = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(admin);
        var queries = scope.ServiceProvider.GetRequiredService<IQueryDispatcher>();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        var access = (await queries.DispatchAsync(new GetSubjectAccess(new SubjectRef("user", userName)), CancellationToken.None))
            .Match(value => value, error => throw error);
        foreach (var assignment in access.Assignments)
            (await commands.DispatchAsync(new RevokeAssignment(assignment.AssignmentId), CancellationToken.None)).IfLeft(error => throw error);
    }

    private static MonolithSystem Start(Subscriber subscriber) => new(Users.All, services: services =>
    {
        services.AddSingleton(subscriber);
        services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(SubscriberHandler)));
    });

    public sealed class Subscriber
    {
        public ConcurrentQueue<Event> Events { get; } = new();

        public Exception? Failure { get; init; }

        public Task<Either<Exception, Unit>> Receive(Event @event)
        {
            Events.Enqueue(@event);
            return Task.FromResult(Failure is null ? Right<Exception, Unit>(unit) : Left<Exception, Unit>(Failure));
        }
    }

    public sealed class SubscriberHandler(Subscriber subscriber) : IEventHandler<RoomRegistered>, IEventHandler<RoomDeactivated>
    {
        public Task<Either<Exception, Unit>> HandleAsync(RoomRegistered message, IMessageContext context, CancellationToken cancellationToken) =>
            subscriber.Receive(message);

        public Task<Either<Exception, Unit>> HandleAsync(RoomDeactivated message, IMessageContext context, CancellationToken cancellationToken) =>
            subscriber.Receive(message);
    }
}
