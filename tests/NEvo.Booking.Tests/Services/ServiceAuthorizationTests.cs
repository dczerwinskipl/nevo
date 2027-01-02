using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.ServiceHosting;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging.Context;
using NEvo.Messaging.Transporting;

namespace NEvo.Booking.Tests.Services;

/// <summary>What the two modes of the services share and what only they have: two trusted issuers and <c>/dispatch</c>.</summary>
public abstract class ServiceAuthorizationScenarios : AuthorizationScenarios
{
    private protected ServicesSystem Services => (ServicesSystem)System;

    protected abstract string Mode { get; }

    // 'admin' is an account of the identity host; the configuration assigns it a role.
    protected override async Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        await ServicesSystem.StartAsync(new([.. users, new User("admin", "reception", Hotels.A)]) { Mode = Mode });

    private protected async Task<string> IdentityUserTokenAsync()
    {
        await Services.Identity.SetPasswordAsync("admin");
        return await Services.Identity.PasswordTokenAsync("admin");
    }

    [Fact]
    public async Task Dispatch_FromServiceOrUser_AcceptsOnlyAServiceAndHandlesItOnce()
    {
        // Arrange
        var service = await Services.Identity.ServiceTokenAsync("roommanagement", ExampleIdentityHost.RoomManagementSecret);
        var registered = new RoomRegistered(Guid.NewGuid(), Hotels.A);
        var envelope = EnvelopeOf(registered);

        // Act & Assert
        foreach (var (token, expected) in new[]
                 {
                     (null, HttpStatusCode.Unauthorized),
                     (System.Token(Module.Availability, Users.ManagerOfA), HttpStatusCode.Forbidden),
                     (await IdentityUserTokenAsync(), HttpStatusCode.Forbidden)
                 })
        {
            (await DispatchAsync(token, envelope)).Should().Be(expected);
        }

        (await InboxAsync()).Should().Be((0, 0));
        // Delivered twice, handled once.
        (await DispatchAsync(service, envelope)).Should().Be(HttpStatusCode.OK);
        (await DispatchAsync(service, envelope)).Should().Be(HttpStatusCode.OK);
        (await InboxAsync()).Should().Be((1, 1));
    }

    /// <summary>What lets one service call another is not a right of a module.</summary>
    [Fact]
    public async Task MyRights_OfAService_DoNotNameThePermissionToCall()
    {
        // Arrange
        // 'reservations' holds rooms.call and availability.call.
        var service = await Services.Identity.ServiceTokenAsync("reservations", ExampleIdentityHost.ReservationsSecret);

        // Act & Assert
        await ShouldHaveNoRightsAsync(System.Client(Module.RoomManagement, service), "/api/room-management/my-rights");
        await ShouldHaveNoRightsAsync(System.Client(Module.Availability, service), "/api/availability/my-rights");
    }

    private object EnvelopeOf(RoomRegistered message)
    {
        using var scope = Services.AvailabilityHost.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders()))
            .Match(dto => dto, error => throw error);
    }

    private async Task<HttpStatusCode> DispatchAsync(string? token, object envelope) =>
        (await Services.AvailabilityHost.Client(token).PostAsJsonAsync("/internal/messages/dispatch", envelope)).StatusCode;

    private async Task<(int Messages, int Handlers)> InboxAsync()
    {
        await using var scope = Services.AvailabilityHost.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        return (await db.InboxProcessedMessages.CountAsync(), await db.InboxProcessedHandlers.CountAsync());
    }
}

public sealed class LocalRolesAuthorizationTests : ServiceAuthorizationScenarios
{
    protected override string Mode => BookingRoleSources.LocalRoles;

    [Fact]
    public async Task Api_RoleClaimInLocalRoles_GrantsNothingAlsoOnAnAssignedUser()
    {
        // Arrange
        var (issuer, audience) = System.Trusted(Module.RoomManagement);
        await System.RoomManagement(Users.ManagerOfB).RegisteredAsync(Hotels.B, "201");
        var key = Convert.FromBase64String(Services.RoomsSettings.Values["Authentication:Schemes:Bearer:SigningKeys:0:Value"]!);
        var claim = $"hotel-manager;hotel={Hotels.B}";

        // Act & Assert
        var unassigned = System.Client(Module.RoomManagement, UserJwts.Sign(key, issuer, "mallory", [claim, "hotel-manager"], audience));
        (await unassigned.GetAsync("/api/room-management/rooms")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var assigned = System.Client(Module.RoomManagement, UserJwts.Sign(key, issuer, Users.ManagerOfA.Name, [claim], audience));
        (await assigned.RoomsAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task LocalRoles_AssignmentsOfTheSettingsFile_AreUsed()
    {
        // Arrange
        // 'maria' manages hotel A in appsettings.Development.json.
        var maria = new User("maria", null);

        // Act
        await System.RoomManagement(maria).RegisteredAsync(Hotels.A, "101");

        // Assert
        (await System.RoomManagement(maria).RoomsAsync()).Total.Should().Be(1);
    }

    [Fact]
    public async Task LocalRoles_UserOfTheIdentityHost_IsAcceptedWithTheConfiguredRole()
    {
        // Arrange
        var token = await IdentityUserTokenAsync();

        // Act & Assert
        (await System.Client(Module.RoomManagement, token).GetAsync("/api/room-management/rooms")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}

public sealed class ClaimsRolesAuthorizationTests : ServiceAuthorizationScenarios
{
    protected override string Mode => BookingRoleSources.ClaimsRoles;

    [Fact]
    public async Task ClaimsRoles_ConfiguredUserWithoutARoleClaim_HasNoAccess()
    {
        // Act & Assert
        // 'maria' and the users of the test are assigned in configuration, which this mode does not read.
        (await System.RoomManagement(new User("maria", null)).GetAsync("/api/room-management/rooms")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await System.RoomManagement(new User(Users.ManagerOfA.Name, null)).GetAsync("/api/room-management/rooms"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // Nor does the identity host give roles.
        (await System.Client(Module.RoomManagement, await IdentityUserTokenAsync()).GetAsync("/api/room-management/rooms"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ClaimsRoles_RoleClaimWithoutAHotel_GivesNothing()
    {
        // Act & Assert
        (await System.RoomManagement(new User("carol", "hotel-manager")).GetAsync("/api/room-management/rooms"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
