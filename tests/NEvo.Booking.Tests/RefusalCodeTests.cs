using System.Reflection;
using FluentAssertions;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Tests.Domain;
using NEvo.Ddd;

namespace NEvo.Booking.Tests;

/// <summary>The codes in Contracts are copies of those of the domain (AC6).</summary>
public sealed class RefusalCodeTests
{
    private static readonly string[] Contracted = typeof(AvailabilityRefusalCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (string)field.GetRawConstantValue()!)
        .ToArray();

    [Fact]
    public void ContractCodes_All_AreCodesOfTheDomain()
    {
        // Arrange
        var domain = typeof(Refusals).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Select(property => ((Refusal)property.GetValue(null)!).Code);

        // Act & Assert
        Contracted.Should().NotBeEmpty().And.BeSubsetOf(domain);
    }

    [Fact]
    public void ContractCodes_OfTheThreeCommands_CoverEveryRefusal()
    {
        // Arrange
        var now = new DateTimeOffset(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var period = Period.Create(new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 5)).ShouldSucceed();
        var hotel = new HotelId(Guid.NewGuid());
        var room = Room.Register(new RoomId(Guid.NewGuid()), hotel);
        room.Hold(new HoldId(Guid.NewGuid()), new ReservationId(Guid.NewGuid()), hotel, period, TimeSpan.FromMinutes(1), now).ShouldSucceed();

        // Act
        // What the domain answers to HoldRoom and ConfirmClaim. ReleaseHold has none, and a lost race has the code of NEvo.
        string[] refused =
        [
            room.Hold(new HoldId(Guid.NewGuid()), new ReservationId(Guid.NewGuid()), hotel, period, TimeSpan.FromMinutes(1), now).ShouldBeRefused().Code,
            room.Hold(new HoldId(Guid.NewGuid()), new ReservationId(Guid.NewGuid()), new HotelId(Guid.NewGuid()), period, TimeSpan.FromMinutes(1), now).ShouldBeRefused().Code,
            room.ConfirmClaim(new HoldId(Guid.NewGuid()), now).ShouldBeRefused().Code
        ];

        // Assert
        Contracted.Should().BeEquivalentTo(refused);
    }
}
