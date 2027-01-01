using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Booking.Hosting;
using NEvo.Booking.Reservations;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;

namespace NEvo.Booking.Tests;

/// <summary>
/// Structural checks for Reservations and the host operations store: S7 handler registration with a missing-handler control,
/// AC43 no <see cref="IServiceProvider"/> in module/API types, and no pending EF model changes for SQL Server migrations.
/// </summary>
public sealed class ReservationsArchitectureTests
{
    private static readonly Type[] HandlerInterfaces =
    [
        typeof(ICommandHandler<>),
        typeof(ICommandHandler<,>),
        typeof(IQueryHandler<,>),
        typeof(IEventHandler<>)
    ];

    [Fact]
    public void AddReservations_RegistersEveryHandlerInAssembly_WithMissingHandlerControl()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddReservations();
        using var provider = services.BuildServiceProvider();
        var registered = provider.GetRequiredService<IOptions<MessageHandlerExtractorConfiguration>>().Value.Handlers;
        var assemblyHandlers = FindHandlers(typeof(ReserveRoomHandler).Assembly);

        // Act & Assert
        MissingHandlers(assemblyHandlers, registered).Should().BeEmpty();

        // Control: omitting a real handler from the registered set is caught by the same check.
        var withoutOne = registered.Where(type => type != typeof(ReserveRoomHandler)).ToHashSet();
        MissingHandlers(assemblyHandlers, withoutOne).Should().ContainSingle().Which.Should().Be(typeof(ReserveRoomHandler));
    }

    [Fact]
    public void ReservationsModuleAndApi_ConstructorsAndMethods_DoNotTakeIServiceProvider()
    {
        // Arrange
        var assemblies = new[]
        {
            typeof(ReserveRoomHandler).Assembly,
            typeof(ReservationRoutes).Assembly
        };

        // Act
        var offenders = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace is not "Microsoft.Extensions.DependencyInjection")
            .SelectMany(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Cast<MethodBase>()
                .Concat(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)))
            .Where(member => member.GetParameters().Any(p => p.ParameterType == typeof(IServiceProvider)))
            .Select(member => $"{member.DeclaringType?.FullName}.{member.Name}")
            .ToList();

        // Assert
        offenders.Should().BeEmpty();
    }

    [Fact]
    public void SqlServerMigrations_ForOperationsAndReservations_HaveNoPendingModelChanges()
    {
        // Arrange
        using var operations = new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer("Server=unused;Database=unused", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", OperationsDbContext.Schema))
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options);
        using var reservations = new ReservationsDbContext(new DbContextOptionsBuilder<ReservationsDbContext>()
            .UseSqlServer("Server=unused;Database=unused", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReservationsDbContext.Schema))
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options);

        // Act & Assert
        operations.Database.HasPendingModelChanges().Should().BeFalse();
        reservations.Database.HasPendingModelChanges().Should().BeFalse();
    }

    private static IReadOnlyList<Type> FindHandlers(Assembly assembly) =>
        assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && type.GetInterfaces().Any(iface => iface.IsGenericType
                                                                && HandlerInterfaces.Contains(iface.GetGenericTypeDefinition())))
            .ToList();

    private static IReadOnlyList<Type> MissingHandlers(IReadOnlyList<Type> assemblyHandlers, IEnumerable<Type> registered)
    {
        var set = registered.ToHashSet();
        return assemblyHandlers.Where(type => !set.Contains(type)).ToList();
    }
}
