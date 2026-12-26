using FluentAssertions;
using NEvo.Booking.RoomManagement.Domain;

namespace NEvo.Booking.Tests.Domain;

public class RoomManagementHotelTests
{
    private static readonly Guid Id = Guid.NewGuid();

    [Fact]
    public void AddedHotel_HasItsData_AndKeepsTheSpacesOfItsName() =>
        Hotel.Add(Id, " Hotel A ").ShouldSucceed().Should().BeEquivalentTo(new { Id, Name = " Hotel A " });

    [Fact]
    public void Add_WithoutAnId_IsRefused() =>
        Hotel.Add(Guid.Empty, "Hotel A").ShouldBeRefused().Should().Be(Refusals.HotelMissingId);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AHotelWithoutAName_IsRefused_AtAddingAndRenaming(string? name)
    {
        var hotel = Hotel.Add(Id, "Hotel A").ShouldSucceed();

        Hotel.Add(Id, name!).ShouldBeRefused().Should().Be(Refusals.HotelInvalidName);
        hotel.Rename(name!).ShouldBeRefused().Should().Be(Refusals.HotelInvalidName);
        hotel.Name.Should().Be("Hotel A");
        hotel.Version.Should().Be(0);
    }

    [Fact]
    public void ANameLongerThanTheLimit_IsRefused_AtAddingAndRenaming()
    {
        var longest = new string('a', Hotel.MaxNameLength);
        var hotel = Hotel.Add(Id, longest).ShouldSucceed();

        Hotel.Add(Id, longest + "a").ShouldBeRefused().Should().Be(Refusals.HotelNameTooLong);
        hotel.Rename(longest + "a").ShouldBeRefused().Should().Be(Refusals.HotelNameTooLong);
        hotel.Name.Should().Be(longest);
    }

    [Fact]
    public void OnlyARealRename_RaisesTheVersion()
    {
        var hotel = Hotel.Add(Id, "Hotel A").ShouldSucceed();

        hotel.Rename("Hotel A").ShouldSucceed();
        hotel.Version.Should().Be(0);
        hotel.Rename("Hotel Baltic").ShouldSucceed();

        hotel.Name.Should().Be("Hotel Baltic");
        hotel.Version.Should().Be(1);
    }
}
