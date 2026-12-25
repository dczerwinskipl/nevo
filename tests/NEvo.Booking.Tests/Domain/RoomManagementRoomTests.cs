using FluentAssertions;
using NEvo.Booking.RoomManagement.Domain;

namespace NEvo.Booking.Tests.Domain;

public class RoomManagementRoomTests
{
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly Guid HotelId = Guid.NewGuid();

    private static Room ARoom() => Room.Register(Id, HotelId, "101", 2).ShouldSucceed();

    [Fact]
    public void RegisteredRoom_IsActive_WithItsData()
    {
        var room = ARoom();

        room.Should().BeEquivalentTo(new { Id, HotelId, Name = "101", Capacity = 2, Status = RoomStatus.Active });
    }

    [Theory]
    [InlineData("", 2, "room.invalid-name")]
    [InlineData("  ", 2, "room.invalid-name")]
    [InlineData("101", 0, "room.invalid-capacity")]
    public void Register_WithoutNameOrCapacity_IsRefused(string name, int capacity, string code) =>
        Room.Register(Id, HotelId, name, capacity).ShouldBeRefused().Code.Should().Be(code);

    [Fact]
    public void ActiveRoom_CanBeChanged()
    {
        var room = ARoom();

        room.Change("Suite", 1).ShouldSucceed();

        room.Name.Should().Be("Suite");
        room.Capacity.Should().Be(1);
    }

    [Fact]
    public void RefusedChange_LeavesTheRoomAsItWas()
    {
        var room = ARoom();

        room.Change("Suite", 0).ShouldBeRefused().Should().Be(Refusals.InvalidCapacity);

        room.Name.Should().Be("101");
        room.Capacity.Should().Be(2);
    }

    [Fact]
    public void InactiveRoom_CannotBeEdited()
    {
        var room = ARoom();
        room.Deactivate().ShouldSucceed();

        room.Change("Suite", 3).ShouldBeRefused().Code.Should().Be("room.inactive");

        room.Name.Should().Be("101");
        room.Capacity.Should().Be(2);
    }

    [Fact]
    public void Deactivation_IsFinal()
    {
        var room = ARoom();
        room.Deactivate().ShouldSucceed();

        room.Deactivate().ShouldBeRefused().Should().Be(Refusals.RoomInactive);

        room.Status.Should().Be(RoomStatus.Inactive);
    }
}
