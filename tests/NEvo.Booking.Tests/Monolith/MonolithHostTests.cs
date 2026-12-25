using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>What only this setup shows: messages of RoomManagement for other modules, and how the host is composed.</summary>
public sealed class MonolithHostTests
{
    [Fact]
    public async Task OtherModules_HearOfARegisteredAndADeactivatedRoom()
    {
        var subscriber = new Subscriber();
        await using var system = Start(subscriber);
        var manager = system.ClientOf(Users.ManagerOfA);

        var roomId = await manager.RegisteredAsync(Hotels.A, "101");
        await (await manager.ChangeAsync(roomId, "Suite")).ShouldBeOkAsync();
        await (await manager.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await (await manager.DeactivateAsync(roomId)).ShouldBeRefusedAsync("room.inactive");

        await Eventually.HoldsAsync(() =>
        {
            subscriber.Events.Should().HaveCount(2);
            subscriber.Events.OfType<RoomRegistered>().Single().Should().BeEquivalentTo(new { RoomId = roomId, HotelId = Hotels.A });
            subscriber.Events.OfType<RoomDeactivated>().Single().Should().BeEquivalentTo(new { RoomId = roomId, HotelId = Hotels.A });
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task WhenAnotherModuleFails_TheRoomIsNotStored()
    {
        var subscriber = new Subscriber { Failure = new InvalidOperationException("The other module fails.") };
        await using var system = Start(subscriber);
        var manager = system.ClientOf(Users.ManagerOfA);

        var response = await manager.RegisterAsync(Guid.NewGuid(), Hotels.A, "101");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await manager.RoomsAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task OtherModules_GetTheNamesOfRooms_WithoutAPermission()
    {
        await using var system = new MonolithSystem(Users.All);
        var manager = system.ClientOf(Users.ManagerOfA);
        var first = await manager.RegisteredAsync(Hotels.A, "101");
        var second = await manager.RegisteredAsync(Hotels.A, "102");

        await using var scope = system.Services.CreateAsyncScope();
        var names = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>()
            .DispatchAsync(new GetRoomNames([first, second, Guid.NewGuid()]), CancellationToken.None);

        names.Match(value => value, error => throw error)
            .Should().BeEquivalentTo([new RoomName(first, "101"), new RoomName(second, "102")]);
    }

    [Fact]
    public async Task TheHost_IsHealthy_HasSwagger_AndNoInboxOrOutbox()
    {
        await using var system = new MonolithSystem(Users.All);
        var client = system.ClientOf(null);

        await (await client.GetAsync("/health")).ShouldBeOkAsync();
        var swagger = await client.GetStringAsync("/swagger/v1/swagger.json");

        swagger.Should().Contain("/api/rooms/deactivate").And.Contain("/api/maintenance/cancel")
            .And.Contain("/api/availability/free-rooms").And.Contain("/api/reservations/withdraw-change").And.Contain("Bearer").And.NotContain("authorizationCode");
        // The commands of other modules have no endpoint.
        JsonDocument.Parse(swagger).RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name)
            .Should().NotContain(p => p.Contains("hold", StringComparison.OrdinalIgnoreCase) || p.Contains("claim", StringComparison.OrdinalIgnoreCase)
                                      || p.Contains("dispatch", StringComparison.OrdinalIgnoreCase));
        system.SqliteTables().Should().BeEquivalentTo("Rooms", "KnownRooms", "Claims", "Maintenances", "Reservations", "audit_records");
    }

    [Fact]
    public async Task WithAnIdentityHostNamed_SwaggerCanSignInThere()
    {
        // Read while the host is being built, so the value comes from the environment of the host's configuration.
        await using var system = new MonolithSystem(Users.All);
        await using var configured = system.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Schemes:NevoIdentity:Authority", "https://identity.test/"));

        var swagger = await configured.CreateClient().GetStringAsync("/swagger/v1/swagger.json");

        swagger.Should().Contain("https://identity.test/connect/authorize").And.Contain("https://identity.test/connect/token");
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
