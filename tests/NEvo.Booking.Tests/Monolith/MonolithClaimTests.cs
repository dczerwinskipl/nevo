using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging.Events;
using static NEvo.Booking.Tests.Monolith.ModuleMessages;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>The handlers of the commands and events that other modules send to Availability.</summary>
public sealed class MonolithClaimTests : IAsyncLifetime
{
    private static readonly Days Stay = new(10, 15);

    private readonly ShiftedClock _clock = new();
    private MonolithSystem _system = default!;
    private Guid _room;

    public async Task InitializeAsync()
    {
        _system = new MonolithSystem(Users.All, services: s => s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock)));
        _room = await _system.ClientOf(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
    }

    public async Task DisposeAsync() => await ((IAsyncDisposable)_system).DisposeAsync();

    private HttpClient Planner => _system.ClientOf(Users.PlannerOfA);

    private async Task<bool> IsFreeAsync(Days days) => (await Planner.FreeRoomsAsync(days)).Contains(_room);

    [Fact]
    public async Task Hold_RepeatedForTakenDays_TakesThemOnce()
    {
        // Arrange
        var hold = AHold(_room, Stay);

        // Act & Assert
        (await _system.SendAsync(hold)).Should().Be("ok");
        (await _system.SendAsync(hold)).Should().Be("ok");

        (await IsFreeAsync(Stay)).Should().BeFalse();
        (await _system.SendAsync(AHold(_room, new(14, 16)))).Should().Be("room.not-available");
        (await _system.SendAsync(AHold(_room, new(15, 16)))).Should().Be("ok");
    }

    [Fact]
    public async Task Hold_UnknownRoomOrAnotherHotel_IsRefusedAsUnknown()
    {
        // Act & Assert
        (await _system.SendAsync(AHold(Guid.NewGuid(), Stay))).Should().Be("room.unknown");
        (await _system.SendAsync(AHold(_room, Stay, hotelId: Hotels.B))).Should().Be("room.unknown");

        (await IsFreeAsync(Stay)).Should().BeTrue();
    }

    [Fact]
    public async Task Hold_WithoutDaysOrDuration_IsAFaultOfTheSender()
    {
        // Act & Assert
        (await _system.SendAsync(AHold(_room, new(10, 10)))).Should().StartWith(nameof(ArgumentException));
        (await _system.SendAsync(AHold(_room, Stay) with { Duration = TimeSpan.Zero })).Should().StartWith(nameof(ArgumentException));

        (await IsFreeAsync(Stay)).Should().BeTrue();
    }

    [Fact]
    public async Task ConfirmClaim_EndedHold_IsRefusedUntilHeldAgain()
    {
        // Arrange
        var hold = AHold(_room, Stay);
        (await _system.SendAsync(hold)).Should().Be("ok");

        // Act
        _clock.Ahead = hold.Duration;

        // Assert
        (await IsFreeAsync(Stay)).Should().BeTrue();
        (await _system.SendAsync(new ConfirmClaim(hold.HoldId))).Should().Be("hold.expired");

        // Act & Assert
        // The same message again holds the days again, under the same hold id.
        (await _system.SendAsync(hold)).Should().Be("ok");
        (await _system.SendAsync(new ConfirmClaim(hold.HoldId))).Should().Be("ok");
    }

    [Fact]
    public async Task ConfirmClaim_ConfirmedClaim_StaysAndCanBeConfirmedAgain()
    {
        // Arrange
        var hold = AHold(_room, Stay);
        (await _system.SendAsync(hold)).Should().Be("ok");

        // Act
        (await _system.SendAsync(new ConfirmClaim(hold.HoldId))).Should().Be("ok");
        _clock.Ahead = TimeSpan.FromDays(1);
        (await _system.SendAsync(new ConfirmClaim(hold.HoldId))).Should().Be("ok");
        (await _system.SendAsync(new ReleaseHold(hold.HoldId))).Should().Be("ok");

        // Assert
        (await IsFreeAsync(Stay)).Should().BeFalse();
    }

    [Fact]
    public async Task ReleaseHold_Repeated_FreesTheRoom()
    {
        // Arrange
        var hold = AHold(_room, Stay);
        (await _system.SendAsync(hold)).Should().Be("ok");

        // Act
        (await _system.SendAsync(new ReleaseHold(hold.HoldId))).Should().Be("ok");
        (await _system.SendAsync(new ReleaseHold(hold.HoldId))).Should().Be("ok");
        (await _system.SendAsync(new ReleaseHold(Guid.NewGuid()))).Should().Be("ok");

        // Assert
        (await IsFreeAsync(Stay)).Should().BeTrue();
        (await _system.SendAsync(new ConfirmClaim(hold.HoldId))).Should().Be("hold.expired");
    }

    [Fact]
    public async Task Claims_HoldAndMaintenance_BlockEachOther()
    {
        // Arrange
        (await _system.SendAsync(AHold(_room, Stay))).Should().Be("ok");

        // Act & Assert
        await (await Planner.PlanAsync(Guid.NewGuid(), _room, new(14, 16))).ShouldBeRefusedAsync("room.not-available");
        var maintenanceId = await Planner.PlannedAsync(_room, new(20, 25));
        await (await Planner.ChangeMaintenanceAsync(maintenanceId, new(14, 25))).ShouldBeRefusedAsync("room.not-available");
        (await _system.SendAsync(AHold(_room, new(24, 26)))).Should().Be("room.not-available");
    }

    [Fact]
    public async Task Deactivation_RoomWithAHold_TakesNoNewOneAndKeepsIt()
    {
        // Arrange
        var hold = AHold(_room, Stay);
        (await _system.SendAsync(hold)).Should().Be("ok");

        // Act
        await (await _system.ClientOf(Users.ManagerOfA).DeactivateAsync(_room)).ShouldBeOkAsync();

        // Assert
        (await _system.SendAsync(AHold(_room, new(20, 25)))).Should().Be("room.not-available");
        (await _system.SendAsync(hold)).Should().Be("ok");
        (await _system.SendAsync(new ConfirmClaim(hold.HoldId))).Should().Be("ok");
    }

    [Fact]
    public async Task RoomEvents_Repeated_ChangeNothing()
    {
        // Arrange
        var hold = AHold(_room, Stay);
        (await _system.SendAsync(hold)).Should().Be("ok");

        // Act
        await PublishAsync(new RoomRegistered(_room, Hotels.A));

        // Assert
        (await _system.SendAsync(AHold(_room, Stay))).Should().Be("room.not-available");

        // Act
        await PublishAsync(new RoomDeactivated(_room, Hotels.A));
        await PublishAsync(new RoomDeactivated(_room, Hotels.A));
        await PublishAsync(new RoomRegistered(_room, Hotels.A));

        // Assert
        (await _system.SendAsync(AHold(_room, new(20, 25)))).Should().Be("room.not-available");
        (await _system.SendAsync(new ConfirmClaim(hold.HoldId))).Should().Be("ok");
    }

    [Fact]
    public async Task RoomEvents_DeactivationBeforeRegistration_Holds()
    {
        // Arrange
        var roomId = Guid.NewGuid();

        // Act
        await PublishAsync(new RoomDeactivated(roomId, Hotels.A));
        await PublishAsync(new RoomRegistered(roomId, Hotels.A));

        // Assert
        (await _system.SendAsync(AHold(roomId, Stay))).Should().Be("room.not-available");
    }

    private async Task PublishAsync(Event @event)
    {
        await using var scope = _system.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(@event, CancellationToken.None);
        result.IfLeft(error => throw error);
    }

    /// <summary>The clock of Availability, which a test can move forward.</summary>
    private sealed class ShiftedClock : TimeProvider
    {
        private readonly DateTimeOffset _start = System.GetUtcNow();

        public TimeSpan Ahead { get; set; }

        // It stands still otherwise, so a hold ends exactly when the test moves to its end.
        public override DateTimeOffset GetUtcNow() => _start + Ahead;
    }
}
