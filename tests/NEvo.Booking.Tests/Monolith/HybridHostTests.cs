extern alias RoomManagementService;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Hosting;
using NEvo.Booking.RoomManagement;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Messaging.Context;
using NEvo.Messaging.Transporting;
using CallRoomManagement = RoomManagementService::NEvo.Booking.RoomManagement.Service.Authorization.CallRoomManagement;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>
/// A hybrid deployment: a host with several modules that also receives messages of other services. The standalone monolith has
/// no dispatch endpoint; such a host switches it on with one call.
/// </summary>
public sealed class HybridHostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostWithSeveralModules_Dispatch_ExistsOnlyWhenSwitchedOn(bool switchedOn)
    {
        // Arrange
        await using var identity = await ExampleIdentityHost.StartAsync();
        using var database = new SqliteTestDatabase("hybrid");
        await using var app = await StartAsync(identity, database, switchedOn);
        var token = await identity.ServiceTokenAsync("reservations", ExampleIdentityHost.ReservationsSecret);

        // Act
        var anonymous = await DispatchAsync(app, null);
        var service = await DispatchAsync(app, token);

        // Assert
        anonymous.StatusCode.Should().Be(switchedOn ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound);
        service.StatusCode.Should().Be(switchedOn ? HttpStatusCode.OK : HttpStatusCode.NotFound);
    }

    private static async Task<HttpResponseMessage> DispatchAsync(WebApplication app, string? token)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var envelope = scope.ServiceProvider.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(new GetRoomNames([Guid.NewGuid()]), new MessageContextHeaders()))
            .Match(dto => dto, error => throw error);
        using var client = app.GetTestClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.PostAsJsonAsync("/internal/messages/dispatch", envelope);
    }

    // Two modules as the monolith composes them, with the roles of configuration in the place of embedded IAM.
    private static async Task<WebApplication> StartAsync(ExampleIdentityHost identity, SqliteTestDatabase database, bool dispatch)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Schemes:NevoIdentity:Authority"] = ExampleIdentityHost.Issuer,
            ["Authentication:Schemes:NevoIdentity:ValidAudiences:0"] = ExampleIdentityHost.Audience,
            ["Authorization:Mode"] = BookingRoleSources.LocalRoles,
            ["Authorization:LocalRoles:Grants:0:Principal"] = "service:reservations",
            ["Authorization:LocalRoles:Grants:0:Permission"] = "rooms.call"
        });
        var services = builder.Services;
        services.AddMessages();
        services.AddCommands();
        services.AddQueries();
        services.AddEvents();
        services.AddTransactionalMessaging();
        services.AddBookingDatabase();
        services.AddBookingDbContext<RoomManagementDbContext>(RoomManagementDbContext.Schema);
        services.AddBookingDbContext<AvailabilityDbContext>(AvailabilityDbContext.Schema);
        services.AddBookingOperations();
        services.AddBookingAudit("booking-hybrid", log => log
            .TrackChangesIn<RoomManagementDbContext>()
            .TrackChangesIn<AvailabilityDbContext>());
        services.AddRoomManagement();
        services.AddAvailability();
        // Before the authentication, whose own step reads the handler.
        services.PostConfigure<JwtBearerOptions>(
            BookingBearerAuthentication.IdentityScheme, o => o.BackchannelHttpHandler = identity.Handler());
        services.AddBookingAuthentication(builder.Configuration, builder.Environment);
        services.AddNevoAuthorization(auth => auth
            .AddRoomManagementPermissions()
            .AddAvailabilityPermissions()
            .AddPermission<CallRoomManagement>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles => roles.AssignBookingRoles(builder.Configuration)));
        TestBookingDatabase.Use(services, database);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapRoomManagementEndpoints();
        app.MapAvailabilityEndpoints();
        if (dispatch)
            app.MapBookingServiceDispatch<CallRoomManagement>(o => o.AcceptQuery<GetRoomNames, IReadOnlyList<RoomName>>());

        await app.MigrateBookingDatabaseAsync();
        await app.StartAsync();
        return app;
    }
}
