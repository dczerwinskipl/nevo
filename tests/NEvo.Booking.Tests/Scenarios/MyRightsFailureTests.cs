extern alias Monolith;

using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.UseCases;
using NEvo.Booking.Reservations.UseCases;
using NEvo.Booking.RoomManagement.UseCases;
using NEvo.Booking.Tests.Monolith;
using NEvo.Booking.Tests.Services;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Booking.Tests.Scenarios;

public sealed class MyRightsFailureTests
{
    public static TheoryData<Module, string> Endpoints => new()
    {
        { Module.RoomManagement, "/api/room-management/my-rights" },
        { Module.Availability, "/api/availability/my-rights" },
        { Module.Reservations, "/api/reservations/my-rights" }
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task MyRights_WhenAccessIsRefusedInMonolith_Returns403(Module module, string path)
    {
        // Arrange
        await using var system = new MonolithSystem(
            [Users.ManagerOfA],
            services: services => FailMyRightsWith(services, () => new UnauthorizedAccessException("Access refused.")));
        var client = system.Client(module, system.Token(module, Users.ManagerOfA));

        // Act
        var response = await client.GetAsync(path);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("nevoOutcome").GetString().Should().Be("forbidden");
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task MyRights_WhenGrantSourceFailsUnexpectedlyInMonolith_Returns500(Module module, string path)
    {
        // Arrange
        var interceptor = new FailingGrantStoreInterceptor();
        await using var system = new MonolithSystem(
            [Users.ManagerOfA],
            services: services =>
            {
                var iam = (Monolith::NEvo.Booking.Monolith.Iam.IamDatabase)services
                    .Single(d => d.ServiceType == typeof(Monolith::NEvo.Booking.Monolith.Iam.IamDatabase)).ImplementationInstance!;
                var previous = iam.Additionally;
                iam.Additionally = options =>
                {
                    previous?.Invoke(options);
                    options.AddInterceptors(interceptor);
                };
            });
        var client = system.Client(module, system.Token(module, Users.ManagerOfA));
        interceptor.Fail = true;

        // Act
        var response = await client.GetAsync(path);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("nevoOutcome").GetString().Should().Be("failed");
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task MyRights_WhenAccessIsRefusedInServices_Returns403(Module module, string path)
    {
        // Arrange
        await using var system = await ServicesSystem.StartAsync(new([Users.ManagerOfA])
        {
            Configure = (rooms, availability) =>
            {
                rooms.Services = services => FailMyRightsWith(services, () => new UnauthorizedAccessException("Access refused."));
                availability.Services = services => FailMyRightsWith(services, () => new UnauthorizedAccessException("Access refused."));
            },
            ConfigureReservations = reservations =>
            {
                reservations.Services = services => FailMyRightsWith(services, () => new UnauthorizedAccessException("Access refused."));
            }
        });
        var client = system.Client(module, system.Token(module, Users.ManagerOfA));

        // Act
        var response = await client.GetAsync(path);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("nevoOutcome").GetString().Should().Be("forbidden");
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task MyRights_WhenGrantSourceFailsUnexpectedlyInServices_Returns500(Module module, string path)
    {
        // Arrange
        var failingProvider = new StubAccessProvider(() => new InvalidOperationException("Grant store failed."));
        await using var system = await ServicesSystem.StartAsync(new([Users.ManagerOfA])
        {
            Configure = (rooms, availability) =>
            {
                rooms.Services = services => services.Replace(ServiceDescriptor.Singleton<IAccessProvider>(failingProvider));
                availability.Services = services => services.Replace(ServiceDescriptor.Singleton<IAccessProvider>(failingProvider));
            },
            ConfigureReservations = reservations =>
            {
                reservations.Services = services => services.Replace(ServiceDescriptor.Singleton<IAccessProvider>(failingProvider));
            }
        });
        var client = system.Client(module, system.Token(module, Users.ManagerOfA));

        // Act
        var response = await client.GetAsync(path);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("nevoOutcome").GetString().Should().Be("failed");
    }

    private static void FailMyRightsWith(IServiceCollection services, Func<Exception> failure)
    {
        services.AddSingleton(new MyRightsFailure(failure));
        services.AddMessageProcessingHandlerMiddleware<MyRightsFailureMiddleware>(MessageProcessingHandlerStage.Custom);
    }

    private sealed record MyRightsFailure(Func<Exception> Create);

    private sealed class MyRightsFailureMiddleware(MyRightsFailure failure) : IMessageProcessingHandlerMiddleware
    {
        public Task<Either<Exception, object>> ExecuteAsync(
            IMessageHandler messageHandler, IMessage message, IMessageContext context,
            Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
            => message is GetMyRoomRights or GetMyAvailabilityRights or GetMyReservationRights
                ? Task.FromResult<Either<Exception, object>>(failure.Create())
                : next();
    }

    private sealed class FailingGrantStoreInterceptor : DbCommandInterceptor
    {
        public bool Fail { get; set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
            => Fail ? throw new InvalidOperationException("Grant store failed.") : result;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            => Fail ? throw new InvalidOperationException("Grant store failed.") : ValueTask.FromResult(result);
    }

    private sealed class StubAccessProvider(Func<Exception> failure) : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, AccessSource>>(failure());
    }
}
