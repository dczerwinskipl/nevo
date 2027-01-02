using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.UseCases;
using NEvo.Booking.RoomManagement.UseCases;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Transporting;

namespace NEvo.Booking.Tests.Services;

/// <summary><c>/dispatch</c>, the way in for other services, and only for them.</summary>
public sealed class ServiceDispatchTests : IAsyncLifetime
{
    private static readonly Days Stay = new(10, 15);

    private ServicesSystem _system = default!;

    public async Task InitializeAsync() => _system = await ServicesSystem.StartAsync(new(Users.All)
    {
        Configure = (rooms, availability) =>
        {
            // The test stands for a service that asks for room names.
            rooms.Values["Authorization:LocalRoles:Grants:0:Principal"] = "service:roommanagement";
            rooms.Values["Authorization:LocalRoles:Grants:0:Permission"] = "rooms.call";
            var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceCalls:TokenEndpoint"] = ExampleIdentityHost.Issuer + "connect/token",
                ["ServiceCalls:ClientId"] = "roommanagement",
                ["ServiceCalls:ClientSecret"] = ExampleIdentityHost.RoomManagementSecret,
                ["ServiceCalls:Addresses:rooms"] = rooms.Address.ToString()
            }).Build();
            availability.Services = services => services.AddBookingServiceDispatcher(settings, "rooms", typeof(GetRoomNames));
        }
    });

    public async Task DisposeAsync() => await _system.DisposeAsync();

    private Task<string> ServiceTokenAsync() =>
        _system.Identity.ServiceTokenAsync("roommanagement", ExampleIdentityHost.RoomManagementSecret);

    [Fact]
    public async Task Dispatch_OfAvailability_TakesEventsOfAnotherServiceOnly()
    {
        // Arrange
        var roomId = Guid.NewGuid();
        var registered = new RoomRegistered(roomId, Hotels.A);
        var user = _system.Token(Module.Availability, Users.ManagerOfA);

        // Act & Assert
        (await DispatchAsync(_system.AvailabilityHost.Services, _system.AvailabilityHost.Client(null), registered))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await DispatchAsync(_system.AvailabilityHost.Services, _system.AvailabilityHost.Client(user), registered))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().BeEmpty();

        await (await DispatchAsync(_system.AvailabilityHost.Services, _system.AvailabilityHost.Client(await ServiceTokenAsync()), registered))
            .ShouldBeOkAsync();
        (await _system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().Equal(roomId);
    }

    [Fact]
    public async Task Dispatch_OfRoomManagement_AnswersRoomNamesToAnotherServiceOnly()
    {
        // Arrange
        var roomId = await _system.RoomManagement(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        var query = new GetRoomNames([roomId]);
        var user = _system.Token(Module.RoomManagement, Users.ManagerOfA);

        // Act & Assert
        (await DispatchAsync(_system.Rooms.Services, _system.Rooms.Client(null), query)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await DispatchAsync(_system.Rooms.Services, _system.Rooms.Client(user), query)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // As a module of another service asks: through its dispatcher, with the token of its service.
        await using var scope = _system.AvailabilityHost.Services.CreateAsyncScope();
        var names = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(query, CancellationToken.None);
        names.Match(value => value, error => throw error).Should().Equal(new RoomName(roomId, "101"));
    }

    [Fact]
    public async Task Dispatch_CommandOfAUserFromAService_IsForbidden()
    {
        // Arrange
        var roomId = await _system.RoomManagement(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        await Eventually.HoldsAsync(async () =>
            (await _system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().Contain(roomId));
        var service = await ServiceTokenAsync();

        // Act & Assert
        (await DispatchAsync(_system.AvailabilityHost.Services, _system.AvailabilityHost.Client(service),
            new PlanMaintenance(Guid.NewGuid(), roomId, Stay.Start, Stay.End))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await DispatchAsync(_system.Rooms.Services, _system.Rooms.Client(service),
            new RegisterRoom(Guid.NewGuid(), Hotels.A, "102", 2, Guid.CreateVersion7()))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await _system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().Equal(roomId);
        (await _system.RoomManagement(Users.ManagerOfA).RoomsAsync()).Total.Should().Be(1);
    }

    [Fact]
    public async Task Dispatch_FromAnUnknownService_IsForbiddenByBothReceivers()
    {
        // Arrange
        var unknown = await _system.Identity.ServiceTokenAsync("unknown", ExampleIdentityHost.UnknownSecret);

        // Act & Assert
        (await DispatchAsync(_system.AvailabilityHost.Services, _system.AvailabilityHost.Client(unknown),
            new RoomRegistered(Guid.NewGuid(), Hotels.A))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await DispatchAsync(_system.Rooms.Services, _system.Rooms.Client(unknown), new GetRoomNames([Guid.NewGuid()])))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Dispatch_EventWithoutAHandler_IsRefusedSoThatTheSenderKeepsIt()
    {
        // Act
        // The service token may call Availability; RoomManagement has granted it in this test. It handles no such event.
        var response = await DispatchAsync(_system.Rooms.Services, _system.Rooms.Client(await ServiceTokenAsync()),
            new RoomRegistered(Guid.NewGuid(), Hotels.A));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"nevoOutcome\":\"failed\"");
    }

    private static async Task<HttpResponseMessage> DispatchAsync(IServiceProvider receiver, HttpClient client, IMessage message)
    {
        using var scope = receiver.CreateScope();
        var envelope = scope.ServiceProvider.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders()))
            .Match(dto => dto, error => throw error);
        return await client.PostAsJsonAsync("/internal/messages/dispatch", envelope);
    }
}
