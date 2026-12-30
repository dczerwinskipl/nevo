using FluentAssertions;
using NEvo.Booking.Reservations;
using NEvo.Booking.Reservations.Contracts;
using NEvo.Booking.Reservations.Domain;
using NEvo.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Booking.Tests.Domain;

public class ReservationEventMapperTests
{
    private static readonly ReservationId Reservation = new(Guid.NewGuid());
    private static readonly HoldId Hold = new(Guid.NewGuid());
    private static readonly HoldId ProposedHold = new(Guid.NewGuid());

    private readonly ReservationEventMapper _mapper = new();

    [Fact]
    public void Map_HoldsGivenUpAndCancelledInOneDispatch_PublishesOnlyTheCancellation()
    {
        // Arrange
        IDomainEvent[] raised = [new HoldGivenUp(Reservation, Hold), new HoldGivenUp(Reservation, ProposedHold), new Cancelled(Reservation)];

        // Act
        var published = _mapper.Map(raised).ToList();

        // Assert
        published.Should().ContainSingle().Which.Should().BeOfType<ReservationCancelled>()
            .Which.ReservationId.Should().Be(Reservation.Value);
    }

    [Fact]
    public void Map_HoldGivenUpWithoutCancelled_PublishesPeriodGivenUp()
    {
        // Arrange
        IDomainEvent[] raised = [new HoldGivenUp(Reservation, Hold)];

        // Act
        var published = _mapper.Map(raised).ToList();

        // Assert
        var givenUp = published.Should().ContainSingle().Which.Should().BeOfType<PeriodGivenUp>().Which;
        (givenUp.ReservationId, givenUp.HoldId).Should().Be((Reservation.Value, Hold.Value));
    }

    [Fact]
    public void Map_CancellationSplitOverTwoDispatches_PublishesBothEvents()
    {
        // Arrange
        IDomainEvent[] first = [new HoldGivenUp(Reservation, Hold)];
        IDomainEvent[] second = [new Cancelled(Reservation)];

        // Act
        List<Event> published = [.. _mapper.Map(first), .. _mapper.Map(second)];

        // Assert
        published.Select(e => e.GetType()).Should().Equal(typeof(PeriodGivenUp), typeof(ReservationCancelled));
    }
}
