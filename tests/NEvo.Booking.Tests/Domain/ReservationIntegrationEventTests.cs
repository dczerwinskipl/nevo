using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Reservations;
using NEvo.Booking.Reservations.Contracts;
using NEvo.Booking.Reservations.Domain;
using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Booking.Tests.Domain;

public class ReservationIntegrationEventTests
{
    [Fact]
    public async Task DispatchAsync_HoldGivenUpAndCancelled_PublishesOneIntegrationEventForEach()
    {
        // Arrange
        var reservation = new ReservationId(Guid.NewGuid());
        var hold = new HoldId(Guid.NewGuid());
        var publisher = new RecordingPublisher();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMessages();
        services.AddReservations();
        services.AddSingleton<IEventPublisher>(publisher);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>();

        // Act
        var result = await dispatcher.DispatchAsync<Reservation>(
            [new HoldGivenUp(reservation, hold), new Cancelled(reservation)], CancellationToken.None);

        // Assert
        result.ShouldSucceed();
        publisher.Published.Should().SatisfyRespectively(
            first =>
            {
                var givenUp = first.Should().BeOfType<PeriodGivenUp>().Which;
                (givenUp.ReservationId, givenUp.HoldId).Should().Be((reservation.Value, hold.Value));
            },
            second => second.Should().BeOfType<ReservationCancelled>().Which.ReservationId.Should().Be(reservation.Value));
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<Event> Published { get; } = [];

        public Task<Either<Exception, Unit>> PublishAsync(Event @event, CancellationToken cancellationToken)
        {
            Published.Add(@event);
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }
}
